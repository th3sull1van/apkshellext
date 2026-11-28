using ApkQuickReader;
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Xml;
using Xunit;

namespace ApkShellext2.Tests
{
    [Collection("RegistrySettings")]
    public class ApkReaderTests
    {
        private static byte[] BuildManifest(
            bool utf8,
            string packageName = "com.example.demo",
            string versionName = "2.5.1",
            uint versionCode = 42,
            string label = "Demo App",
            uint? labelResId = null,
            string iconPath = "res/drawable/ic_launcher.png",
            uint? iconResId = null,
            uint? debuggableRawValue = null)
        {
            var xml = new BinaryXmlBuilder(utf8);
            uint pkgVal = xml.AddString(packageName);
            uint verNameVal = xml.AddString(versionName);

            xml.StartElement("manifest",
                ("package", DATA_TYPE.TYPE_STRING, pkgVal),
                ("versionName", DATA_TYPE.TYPE_STRING, verNameVal),
                ("versionCode", DATA_TYPE.TYPE_INT_DEC, versionCode));

            var appAttrs = new System.Collections.Generic.List<(string, DATA_TYPE, uint)>();
            if (labelResId.HasValue)
                appAttrs.Add(("label", DATA_TYPE.TYPE_REFERENCE, labelResId.Value));
            else if (label != null)
                appAttrs.Add(("label", DATA_TYPE.TYPE_STRING, xml.AddString(label)));

            if (iconResId.HasValue)
                appAttrs.Add(("icon", DATA_TYPE.TYPE_REFERENCE, iconResId.Value));
            else if (iconPath != null)
                appAttrs.Add(("icon", DATA_TYPE.TYPE_STRING, xml.AddString(iconPath)));

            if (debuggableRawValue.HasValue)
                appAttrs.Add(("debuggable", DATA_TYPE.TYPE_INT_BOOLEAN, debuggableRawValue.Value));

            xml.StartElement("application", appAttrs.ToArray());
            xml.EndElement("application");
            xml.EndElement("manifest");
            return xml.Build();
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ValidApk_Utf8AndUtf16StringPools_ReadsMetadataAndPublisher(bool utf8)
        {
            var arsc = new ArscBuilder(packageId: 0x7F, utf8: utf8);
            uint appLabelStr = arsc.AddGlobalString(utf8 ? "UTF8 App \u00E9" : "UTF16 App \u4E2D\u6587");
            arsc.AddTypeChunk(typeId: 1, density: 0, (DATA_TYPE.TYPE_STRING, appLabelStr));

            byte[] manifest = BuildManifest(
                utf8: utf8,
                packageName: "com.acme.widgets.sample",
                versionName: "3.14.15",
                versionCode: 314,
                labelResId: 0x7F010000u,
                iconPath: "res/drawable/icon.png",
                debuggableRawValue: 0u);

            byte[] apkBytes = ZipFixtureHelper.CreateZip(
                ("AndroidManifest.xml", manifest),
                ("resources.arsc", arsc.Build()),
                ("res/drawable/icon.png", ZipFixtureHelper.CreateSolidPng(32, 32, Color.Blue)));

            using (var ms = new MemoryStream(apkBytes))
            using (var reader = new ApkReader(ms))
            {
                Assert.Equal(AppPackageReader.AppType.AndroidApp, reader.Type);
                Assert.Equal(utf8 ? "UTF8 App \u00E9" : "UTF16 App \u4E2D\u6587", reader.AppName);
                Assert.Equal("com.acme.widgets.sample", reader.PackageName);
                Assert.Equal("3.14.15", reader.Version);
                Assert.Equal("314", reader.Revision);
                Assert.Equal("com.acme.widgets", reader.Publisher);
                Assert.False(reader.Debuggable);
            }
        }

        [Theory]
        [InlineData(0u, false, "false")]
        [InlineData(1u, true, "true")]
        [InlineData(0xFFFFFFFFu, true, "true")]
        public void Debuggable_TypeIntBoolean_ParsesCorrectlyInQuickSearchAndExtractCompressedXml(
            uint rawValue, bool expectedBool, string expectedXmlText)
        {
            byte[] manifest = BuildManifest(utf8: true, debuggableRawValue: rawValue);
            byte[] apkBytes = ZipFixtureHelper.CreateZip(("AndroidManifest.xml", manifest));

            using (var ms = new MemoryStream(apkBytes))
            using (var reader = new ApkReader(ms))
            {
                Assert.Equal(expectedBool, reader.Debuggable);

                XmlDocument doc = reader.ExtractCompressedXml("AndroidManifest.xml");
                Assert.NotNull(doc);
                XmlElement appNode = (XmlElement)doc.SelectSingleNode("/manifest/application");
                Assert.NotNull(appNode);
                Assert.Equal(expectedXmlText, appNode.GetAttribute("debuggable"));
            }
        }

        [Fact]
        public void ZipEntryAtIndexZero_IconIsFirstEntry_ReturnsValid64x64Bitmap()
        {
            byte[] pngBytes = ZipFixtureHelper.CreateSolidPng(48, 48, Color.FromArgb(255, 0x22, 0xCC, 0x44));
            byte[] manifest = BuildManifest(utf8: true, iconPath: "icon_at_zero.png");

            // Icon MUST be the very first entry in the ZIP (index == 0)
            byte[] apkBytes = ZipFixtureHelper.CreateZip(
                ("icon_at_zero.png", pngBytes),
                ("AndroidManifest.xml", manifest));

            using (var ms = new MemoryStream(apkBytes))
            using (var reader = new ApkReader(ms))
            using (Bitmap icon = reader.getIcon(new Size(64, 64)))
            {
                Assert.NotNull(icon);
                Assert.Equal(64, icon.Width);
                Assert.Equal(64, icon.Height);
                Color center = icon.GetPixel(32, 32);
                Assert.Equal(255, center.A);
                Assert.True(center.G > 180 && center.R < 60 && center.B < 90,
                    $"Expected greenish icon pixel from entry 0, got {center}");
            }
        }

        [Fact]
        public void ApplyFilter_SkipsXmlBeforeRasterPngAndIgnoresDensityAnyAndNone()
        {
            const ushort DENSITY_ANY = 65534;
            const ushort DENSITY_NONE = 65535;

            var arsc = new ArscBuilder(packageId: 0x7F, utf8: true);
            uint xmlIdx = arsc.AddGlobalString("res/mipmap-anydpi-v26/ic_launcher.xml");
            uint mdpiIdx = arsc.AddGlobalString("res/mipmap-mdpi/ic_launcher.png");
            uint xxhdpiIdx = arsc.AddGlobalString("res/mipmap-xxhdpi/ic_launcher.png");
            uint anyIdx = arsc.AddGlobalString("res/mipmap-any/ic_launcher.png");
            uint noneIdx = arsc.AddGlobalString("res/mipmap-none/ic_launcher.png");

            // Order matters: .xml comes FIRST (regression: old code broke out of loop early)
            arsc.AddTypeChunk(typeId: 2, density: DENSITY_ANY, (DATA_TYPE.TYPE_STRING, xmlIdx));
            arsc.AddTypeChunk(typeId: 2, density: 160, (DATA_TYPE.TYPE_STRING, mdpiIdx));
            arsc.AddTypeChunk(typeId: 2, density: 480, (DATA_TYPE.TYPE_STRING, xxhdpiIdx));
            arsc.AddTypeChunk(typeId: 2, density: DENSITY_ANY, (DATA_TYPE.TYPE_STRING, anyIdx));
            arsc.AddTypeChunk(typeId: 2, density: DENSITY_NONE, (DATA_TYPE.TYPE_STRING, noneIdx));

            byte[] manifest = BuildManifest(utf8: true, iconResId: 0x7F020000u);

            // Distinct colors per density so we verify the exact selected PNG
            byte[] apkBytes = ZipFixtureHelper.CreateZip(
                ("AndroidManifest.xml", manifest),
                ("resources.arsc", arsc.Build()),
                ("res/mipmap-mdpi/ic_launcher.png", ZipFixtureHelper.CreateSolidPng(32, 32, Color.Red)),
                ("res/mipmap-xxhdpi/ic_launcher.png", ZipFixtureHelper.CreateSolidPng(32, 32, Color.Lime)),
                ("res/mipmap-any/ic_launcher.png", ZipFixtureHelper.CreateSolidPng(32, 32, Color.Blue)),
                ("res/mipmap-none/ic_launcher.png", ZipFixtureHelper.CreateSolidPng(32, 32, Color.Yellow)));

            using (var reg = new RegistryScope("SupportAdaptiveIcon"))
            {
                reg.SetString("SupportAdaptiveIcon", "False");

                using (var ms = new MemoryStream(apkBytes))
                using (var reader = new ApkReader(ms))
                using (Bitmap icon = reader.getIcon(new Size(64, 64)))
                {
                    Assert.NotNull(icon);
                    Color pixel = icon.GetPixel(32, 32);
                    // Expect Lime (0, 255, 0) from 480dpi xxhdpi PNG
                    Assert.True(pixel.G > 200 && pixel.R < 50 && pixel.B < 50,
                        $"Expected 480dpi green PNG, got {pixel}");
                }
            }
        }

        [Fact]
        public void ColorParsing_SixDigitHexIsOpaque_AndShapeWithoutShapeAttrDefaultsToRectangle()
        {
            // Shape XML without "shape" attribute and solid color="#112233" (6-digit hex)
            var shapeXml = new BinaryXmlBuilder(utf8: true);
            uint colorIdx = shapeXml.AddString("#112233");
            shapeXml.StartElement("shape");
            shapeXml.StartElement("solid", ("color", DATA_TYPE.TYPE_STRING, colorIdx));
            shapeXml.EndElement("solid");
            shapeXml.EndElement("shape");

            byte[] manifest = BuildManifest(utf8: true, iconPath: "res/drawable/bg_shape.xml");
            byte[] apkBytes = ZipFixtureHelper.CreateZip(
                ("AndroidManifest.xml", manifest),
                ("res/drawable/bg_shape.xml", shapeXml.Build()));

            using (var ms = new MemoryStream(apkBytes))
            using (var reader = new ApkReader(ms))
            {
                // Verify stringToColor directly via reflection as well
                MethodInfo stringToColor = typeof(ApkReader).GetMethod("stringToColor", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(stringToColor);

                Color c6 = (Color)stringToColor.Invoke(reader, new object[] { "#112233" });
                Assert.Equal(255, c6.A);
                Assert.Equal(0x11, c6.R);
                Assert.Equal(0x22, c6.G);
                Assert.Equal(0x33, c6.B);

                Color c3 = (Color)stringToColor.Invoke(reader, new object[] { "#369" });
                Assert.Equal(255, c3.A);
                Assert.Equal(0x33, c3.R);
                Assert.Equal(0x66, c3.G);
                Assert.Equal(0x99, c3.B);

                Color c8 = (Color)stringToColor.Invoke(reader, new object[] { "#80112233" });
                Assert.Equal(0x80, c8.A);
                Assert.Equal(0x11, c8.R);

                using (Bitmap bmp = reader.getImage("res/drawable/bg_shape.xml", new Size(32, 32)))
                {
                    Assert.NotNull(bmp);
                    // Corner pixel is filled because default shape is rectangle (oval would leave (0,0) transparent)
                    Color corner = bmp.GetPixel(0, 0);
                    Assert.Equal(255, corner.A);
                    Assert.Equal(0x11, corner.R);
                    Assert.Equal(0x22, corner.G);
                    Assert.Equal(0x33, corner.B);
                }
            }
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(false, false)]
        public void AdaptiveIcon_MissingBackgroundOrForeground_DoesNotCrash(bool includeBg, bool includeFg)
        {
            var adaptiveXml = new BinaryXmlBuilder(utf8: true);
            uint bgColorIdx = adaptiveXml.AddString("#FF336699");
            uint fgPathIdx = adaptiveXml.AddString("res/drawable/fg.png");
            adaptiveXml.StartElement("adaptive-icon");
            if (includeBg)
            {
                adaptiveXml.StartElement("background", ("drawable", DATA_TYPE.TYPE_STRING, bgColorIdx));
                adaptiveXml.EndElement("background");
            }
            if (includeFg)
            {
                adaptiveXml.StartElement("foreground", ("drawable", DATA_TYPE.TYPE_STRING, fgPathIdx));
                adaptiveXml.EndElement("foreground");
            }
            adaptiveXml.EndElement("adaptive-icon");

            byte[] manifest = BuildManifest(utf8: true, iconPath: "res/drawable/ic_adaptive.xml");
            byte[] apkBytes = ZipFixtureHelper.CreateZip(
                ("AndroidManifest.xml", manifest),
                ("res/drawable/ic_adaptive.xml", adaptiveXml.Build()),
                ("res/drawable/fg.png", ZipFixtureHelper.CreateSolidPng(32, 32, Color.Red)));

            using (var ms = new MemoryStream(apkBytes))
            using (var reader = new ApkReader(ms))
            using (Bitmap bmp = reader.getImage("res/drawable/ic_adaptive.xml", new Size(48, 48)))
            {
                Assert.NotNull(bmp);
                Assert.Equal(48, bmp.Width);
                Assert.Equal(48, bmp.Height);
            }
        }

        [Fact]
        public void ExtractCompressedXml_UnknownAttrIdFallback_DoesNotThrowXmlException()
        {
            var xml = new BinaryXmlBuilder(utf8: true);
            uint elemIdx = xml.AppendRawString("manifest");
            // Empty string at index 1 + unknown resource ID 0x7F999999 => fallback "(0x00000001)"
            uint unknownAttrNameIdx = xml.AppendRawString("");
            uint valIdx = xml.AppendRawString("hello");
            xml.SetResourceMap(0u, 0x7F999999u);

            xml.StartElementByIndex(elemIdx, (unknownAttrNameIdx, DATA_TYPE.TYPE_STRING, valIdx));
            xml.EndElement("manifest");

            byte[] apkBytes = ZipFixtureHelper.CreateZip(("AndroidManifest.xml", xml.Build()));

            using (var ms = new MemoryStream(apkBytes))
            using (var reader = new ApkReader(ms))
            {
                XmlDocument doc = reader.ExtractCompressedXml("AndroidManifest.xml");
                Assert.NotNull(doc);
                Assert.NotNull(doc.DocumentElement);
                Assert.Equal("manifest", doc.DocumentElement.Name);
                Assert.Equal("hello", doc.DocumentElement.GetAttribute("attr_0x00000001"));
            }
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-4)]
        public void Fuzz_MalformedChunkSizeInManifestAndArsc_CompletesFastWithoutHanging(int badChunkSize)
        {
            // 1. Malformed chunk in AndroidManifest.xml right after valid string pool
            var badManifest = new BinaryXmlBuilder(utf8: true);
            badManifest.AddString("manifest");
            byte[] badChunk = new byte[12];
            BitConverter.GetBytes((ushort)RES_TYPE.RES_XML_START_ELEMENT_TYPE).CopyTo(badChunk, 0);
            BitConverter.GetBytes((ushort)16).CopyTo(badChunk, 2);
            BitConverter.GetBytes(badChunkSize).CopyTo(badChunk, 4);
            badManifest.AddRawChunk(badChunk);

            byte[] apk1 = ZipFixtureHelper.CreateZip(("AndroidManifest.xml", badManifest.Build()));

            var sw = Stopwatch.StartNew();
            using (var ms = new MemoryStream(apk1))
            using (var reader = new ApkReader(ms))
            {
                Assert.Equal("", reader.PackageName);
                XmlDocument doc = reader.ExtractCompressedXml("AndroidManifest.xml");
                Assert.NotNull(doc);
            }
            sw.Stop();
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"Manifest fuzz took {sw.Elapsed}");

            // 2. Malformed chunk in resources.arsc
            var badArsc = new ArscBuilder(packageId: 0x7F, utf8: true);
            badArsc.AddGlobalString("placeholder");
            byte[] badTypeChunk = new byte[16];
            BitConverter.GetBytes((ushort)RES_TYPE.RES_TABLE_TYPE_TYPE).CopyTo(badTypeChunk, 0);
            BitConverter.GetBytes((ushort)24).CopyTo(badTypeChunk, 2);
            BitConverter.GetBytes(badChunkSize).CopyTo(badTypeChunk, 4);
            badArsc.AddRawTypeChunk(badTypeChunk);

            byte[] validManifestRef = BuildManifest(utf8: true, labelResId: 0x7F010000u);
            byte[] apk2 = ZipFixtureHelper.CreateZip(
                ("AndroidManifest.xml", validManifestRef),
                ("resources.arsc", badArsc.Build()));

            sw.Restart();
            using (var ms = new MemoryStream(apk2))
            using (var reader = new ApkReader(ms))
            {
                string label = reader.AppName;
                Assert.Equal("(0x7F010000)", label);
            }
            sw.Stop();
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"ARSC fuzz took {sw.Elapsed}");
        }

        [Fact]
        public void Fuzz_MalformedArscEntryCountConfigSizeAndCyclicReference_CompletesFast()
        {
            var arsc = new ArscBuilder(packageId: 0x7F, utf8: true);
            arsc.AddGlobalString("unused");

            // Type 1: entryCount = 0 (res.EntryID 0 >= entryCount)
            arsc.AddCustomTypeChunk(typeId: 1, entryCountHeader: 0, configSizeHeader: 16, configBody: new byte[12]);

            // Type 2: config_size = 0 (invalid < 4)
            arsc.AddCustomTypeChunk(typeId: 2, entryCountHeader: 1, configSizeHeader: 0, configBody: new byte[12],
                (DATA_TYPE.TYPE_STRING, 0u));

            // Type 3: config_size = 0x7FFFFFFF (huge OOM trap)
            arsc.AddCustomTypeChunk(typeId: 3, entryCountHeader: 1, configSizeHeader: int.MaxValue, configBody: new byte[12],
                (DATA_TYPE.TYPE_STRING, 0u));

            // Type 4: cyclic TYPE_REFERENCE loop: 0x7F040000 -> 0x7F040001 -> 0x7F040000
            arsc.AddTypeChunk(typeId: 4, density: 160,
                (DATA_TYPE.TYPE_REFERENCE, 0x7F040001u),
                (DATA_TYPE.TYPE_REFERENCE, 0x7F040000u));

            var manifest = new BinaryXmlBuilder(utf8: true);
            manifest.StartElement("manifest",
                ("a", DATA_TYPE.TYPE_REFERENCE, 0x7F010000u),
                ("b", DATA_TYPE.TYPE_REFERENCE, 0x7F020000u),
                ("c", DATA_TYPE.TYPE_REFERENCE, 0x7F030000u),
                ("d", DATA_TYPE.TYPE_REFERENCE, 0x7F040000u));
            manifest.EndElement("manifest");

            byte[] apkBytes = ZipFixtureHelper.CreateZip(
                ("AndroidManifest.xml", manifest.Build()),
                ("resources.arsc", arsc.Build()));

            var sw = Stopwatch.StartNew();
            using (var ms = new MemoryStream(apkBytes))
            using (var reader = new ApkReader(ms))
            {
                Assert.Equal("(0x7F010000)", reader.getAttribute("manifest", "a"));
                Assert.Equal("(0x7F020000)", reader.getAttribute("manifest", "b"));
                Assert.Equal("(0x7F030000)", reader.getAttribute("manifest", "c"));
                Assert.Equal("(0x7F040000)", reader.getAttribute("manifest", "d"));
            }
            sw.Stop();
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"ARSC malformed/cycle test took {sw.Elapsed}");
        }

        [Fact]
        public void MissingManifestOrMissingArsc_HandlesCleanlyAndDoesNotLeakFileHandle()
        {
            using (var tmp = new TempDirectory())
            {
                // 1. Missing AndroidManifest.xml -> throws cleanly, file is deletable immediately
                byte[] noManifestZip = ZipFixtureHelper.CreateZip(("dummy.txt", new byte[] { 1, 2, 3 }));
                string noManifestPath = tmp.WriteFile("no_manifest.apk", noManifestZip);

                Assert.Throws<EntryPointNotFoundException>(() =>
                {
                    using (new ApkReader(noManifestPath)) { }
                });
                File.Delete(noManifestPath);
                Assert.False(File.Exists(noManifestPath));

                // 2. Missing resources.arsc -> opens cleanly, resolves inline strings, handles resource ref without crashing, releases handle on Dispose
                byte[] manifestOnlyZip = ZipFixtureHelper.CreateZip(
                    ("AndroidManifest.xml", BuildManifest(utf8: true, labelResId: 0x7F010000u, packageName: "com.test.noarsc")));
                string noArscPath = tmp.WriteFile("no_arsc.apk", manifestOnlyZip);

                using (var reader = new ApkReader(noArscPath))
                {
                    Assert.Equal("com.test.noarsc", reader.PackageName);
                    Assert.Equal("(0x7F010000)", reader.AppName);
                }
                File.Delete(noArscPath);
                Assert.False(File.Exists(noArscPath));
            }
        }

        private static uint FloatBits(float value)
        {
            return BitConverter.ToUInt32(BitConverter.GetBytes(value), 0);
        }

        [Fact]
        public void VectorDrawable_SmallViewportAt256x256_RendersAntiAliasedWithGroupTransformsAndStroke()
        {
            var vectorXml = new BinaryXmlBuilder(utf8: true);
            uint trianglePath = vectorXml.AddString("M0,2 L8,2 L8,18 Z");
            uint strokePath = vectorXml.AddString("M2,21 L22,21");

            vectorXml.StartElement("vector",
                ("viewportWidth", DATA_TYPE.TYPE_FLOAT, FloatBits(24f)),
                ("viewportHeight", DATA_TYPE.TYPE_FLOAT, FloatBits(24f)));

            // Group translates X by +4 and scales X by 2 => path X [0..8] becomes [4..20] in 24x24 viewport
            vectorXml.StartElement("group",
                ("translateX", DATA_TYPE.TYPE_FLOAT, FloatBits(4f)),
                ("scaleX", DATA_TYPE.TYPE_FLOAT, FloatBits(2f)));
            vectorXml.StartElement("path",
                ("pathData", DATA_TYPE.TYPE_STRING, trianglePath),
                ("fillColor", DATA_TYPE.TYPE_INT_COLOR_ARGB8, 0xFF0088FFu));
            vectorXml.EndElement("path");
            vectorXml.EndElement("group");

            // Stroke-only path along y=21 (maps to y≈224 at 256x256)
            vectorXml.StartElement("path",
                ("pathData", DATA_TYPE.TYPE_STRING, strokePath),
                ("strokeColor", DATA_TYPE.TYPE_INT_COLOR_ARGB8, 0xFFFF2200u),
                ("strokeWidth", DATA_TYPE.TYPE_FLOAT, FloatBits(2f)));
            vectorXml.EndElement("path");

            vectorXml.EndElement("vector");

            byte[] manifest = BuildManifest(utf8: true, iconPath: "res/drawable/ic_vector.xml");
            byte[] apkBytes = ZipFixtureHelper.CreateZip(
                ("AndroidManifest.xml", manifest),
                ("res/drawable/ic_vector.xml", vectorXml.Build()));

            using (var ms = new MemoryStream(apkBytes))
            using (var reader = new ApkReader(ms))
            using (Bitmap bmp = reader.getIcon(new Size(256, 256)))
            {
                Assert.NotNull(bmp);
                Assert.Equal(256, bmp.Width);
                Assert.Equal(256, bmp.Height);

                // Left of translateX=4 (x=10 in 256px => 0.94 in 24vp) must stay transparent
                Assert.Equal(0, bmp.GetPixel(10, 100).A);

                // Inside transformed triangle past unscaled x=8:
                // (180, 60) in 256px => (16.875, 5.625) in 24vp, inside triangle (4,2)-(20,2)-(20,18)
                Color inside = bmp.GetPixel(180, 60);
                Assert.Equal(255, inside.A);
                Assert.True(inside.B > 220 && inside.G > 110 && inside.R < 30,
                    $"Expected transformed blue fill at (180,60), got {inside}");

                // Anti-aliasing check: diagonal edge from (4,2)->(20,18) must produce semi-transparent edge pixels
                int antiAliasedPixels = 0;
                for (int y = 30; y < 185; y++)
                {
                    for (int x = 40; x < 215; x++)
                    {
                        byte a = bmp.GetPixel(x, y).A;
                        if (a > 0 && a < 255)
                            antiAliasedPixels++;
                    }
                }
                Assert.True(antiAliasedPixels > 20,
                    $"Expected smooth anti-aliased diagonal edge pixels at 256x256, found {antiAliasedPixels}");

                // Stroke-only horizontal line at y=21/24*256=224 must be rendered in red
                Color strokePixel = bmp.GetPixel(128, 224);
                Assert.Equal(255, strokePixel.A);
                Assert.True(strokePixel.R > 220 && strokePixel.G < 60 && strokePixel.B < 30,
                    $"Expected red stroke pixel at (128,224), got {strokePixel}");
            }
        }

        [Fact]
        public void VectorDrawable_Aapt2MultiStopLinearGradient_RendersOpaqueGradientAcrossBitmap()
        {
            // AAPT2 multi-stop gradient XML using <item color="..." offset="..." /> (no startColor/endColor)
            var gradientXml = new BinaryXmlBuilder(utf8: true);
            gradientXml.StartElement("gradient",
                ("type", DATA_TYPE.TYPE_INT_DEC, 0u), // linear
                ("startX", DATA_TYPE.TYPE_FLOAT, FloatBits(0f)),
                ("startY", DATA_TYPE.TYPE_FLOAT, FloatBits(0f)),
                ("endX", DATA_TYPE.TYPE_FLOAT, FloatBits(108f)),
                ("endY", DATA_TYPE.TYPE_FLOAT, FloatBits(108f)));

            gradientXml.StartElement("item",
                ("color", DATA_TYPE.TYPE_INT_COLOR_ARGB8, 0xFFFF0000u),
                ("offset", DATA_TYPE.TYPE_FLOAT, FloatBits(0f)));
            gradientXml.EndElement("item");

            gradientXml.StartElement("item",
                ("color", DATA_TYPE.TYPE_INT_COLOR_ARGB8, 0xFF00FF00u),
                ("offset", DATA_TYPE.TYPE_FLOAT, FloatBits(0.5f)));
            gradientXml.EndElement("item");

            gradientXml.StartElement("item",
                ("color", DATA_TYPE.TYPE_INT_COLOR_ARGB8, 0xFF0000FFu),
                ("offset", DATA_TYPE.TYPE_FLOAT, FloatBits(1f)));
            gradientXml.EndElement("item");

            gradientXml.EndElement("gradient");

            // 108x108 vector referencing the AAPT2 gradient XML
            var vectorXml = new BinaryXmlBuilder(utf8: true);
            uint rectPath = vectorXml.AddString("M0,0 L108,0 L108,108 L0,108 Z");
            uint gradRef = vectorXml.AddString("res/drawable/$ic_bg__0.xml");

            vectorXml.StartElement("vector",
                ("viewportWidth", DATA_TYPE.TYPE_FLOAT, FloatBits(108f)),
                ("viewportHeight", DATA_TYPE.TYPE_FLOAT, FloatBits(108f)));
            vectorXml.StartElement("path",
                ("pathData", DATA_TYPE.TYPE_STRING, rectPath),
                ("fillColor", DATA_TYPE.TYPE_STRING, gradRef));
            vectorXml.EndElement("path");
            vectorXml.EndElement("vector");

            byte[] manifest = BuildManifest(utf8: true, iconPath: "res/drawable/ic_bg.xml");
            byte[] apkBytes = ZipFixtureHelper.CreateZip(
                ("AndroidManifest.xml", manifest),
                ("res/drawable/ic_bg.xml", vectorXml.Build()),
                ("res/drawable/$ic_bg__0.xml", gradientXml.Build()));

            using (var ms = new MemoryStream(apkBytes))
            using (var reader = new ApkReader(ms))
            using (Bitmap bmp = reader.getIcon(new Size(256, 256)))
            {
                Assert.NotNull(bmp);
                Assert.Equal(256, bmp.Width);
                Assert.Equal(256, bmp.Height);

                Color topLeft = bmp.GetPixel(8, 8);
                Color center = bmp.GetPixel(128, 128);
                Color bottomRight = bmp.GetPixel(248, 248);
                Color topRight = bmp.GetPixel(248, 8);

                Assert.Equal(255, topLeft.A);
                Assert.True(topLeft.R > 200 && topLeft.B < 60, $"Expected red near start stop, got {topLeft}");

                Assert.Equal(255, center.A);
                Assert.True(center.G > 180 && center.R < 80 && center.B < 80, $"Expected green near 0.5 stop, got {center}");

                Assert.Equal(255, bottomRight.A);
                Assert.True(bottomRight.B > 200 && bottomRight.R < 60, $"Expected blue near end stop, got {bottomRight}");

                // Off-diagonal corner lies on the 0.5 projection plane (clamped, not wrapped)
                Assert.Equal(255, topRight.A);
                Assert.True(topRight.G > 160, $"Expected clamped green midpoint at top-right corner, got {topRight}");
            }
        }

        [Fact]
        public void ApkReader_IconProperty_Returns256x256ByDefault()
        {
            byte[] pngBytes = ZipFixtureHelper.CreateSolidPng(64, 64, Color.Indigo);
            byte[] manifest = BuildManifest(utf8: true, iconPath: "res/drawable/ic_launcher.png");
            byte[] apkBytes = ZipFixtureHelper.CreateZip(
                ("AndroidManifest.xml", manifest),
                ("res/drawable/ic_launcher.png", pngBytes));

            using (var ms = new MemoryStream(apkBytes))
            using (var reader = new ApkReader(ms))
            using (Bitmap icon = reader.Icon)
            {
                Assert.NotNull(icon);
                Assert.Equal(256, icon.Width);
                Assert.Equal(256, icon.Height);
            }
        }

        [Fact]
        public void AdaptiveIcon_AndroidFrameworkColorBlackWithVectorForeground_RendersOpaqueBlackBgAndCrispFg()
        {
            const uint AndroidColorBlack = 0x0106000Cu;

            var fgVector = new BinaryXmlBuilder(utf8: true);
            uint fgPath = fgVector.AddString("M34,34 L74,34 L74,74 L34,74 Z");
            fgVector.StartElement("vector",
                ("viewportWidth", DATA_TYPE.TYPE_FLOAT, FloatBits(108f)),
                ("viewportHeight", DATA_TYPE.TYPE_FLOAT, FloatBits(108f)));
            fgVector.StartElement("path",
                ("pathData", DATA_TYPE.TYPE_STRING, fgPath),
                ("fillColor", DATA_TYPE.TYPE_INT_COLOR_ARGB8, 0xFF22C55Eu));
            fgVector.EndElement("path");
            fgVector.EndElement("vector");

            var adaptiveXml = new BinaryXmlBuilder(utf8: true);
            uint fgPathStr = adaptiveXml.AddString("res/drawable/ic_fg_vec.xml");
            adaptiveXml.StartElement("adaptive-icon");
            adaptiveXml.StartElement("background", ("drawable", DATA_TYPE.TYPE_REFERENCE, AndroidColorBlack));
            adaptiveXml.EndElement("background");
            adaptiveXml.StartElement("foreground", ("drawable", DATA_TYPE.TYPE_STRING, fgPathStr));
            adaptiveXml.EndElement("foreground");
            adaptiveXml.EndElement("adaptive-icon");

            byte[] manifest = BuildManifest(utf8: true, iconPath: "res/mipmap-anydpi-v26/ic_launcher.xml");
            byte[] apkBytes = ZipFixtureHelper.CreateZip(
                ("AndroidManifest.xml", manifest),
                ("res/mipmap-anydpi-v26/ic_launcher.xml", adaptiveXml.Build()),
                ("res/drawable/ic_fg_vec.xml", fgVector.Build()));

            using (var reg = new RegistryScope("AdaptiveIconMask"))
            {
                reg.SetString("AdaptiveIconMask", null); // default = Squircle

                using (var ms = new MemoryStream(apkBytes))
                using (var reader = new ApkReader(ms))
                using (Bitmap bmp = reader.getIcon(new Size(256, 256)))
                {
                    Assert.NotNull(bmp);
                    Assert.Equal(256, bmp.Width);
                    Assert.Equal(256, bmp.Height);

                    // Default Squircle mask keeps outer corner transparent
                    Assert.Equal(0, bmp.GetPixel(0, 0).A);

                    // Interior background region inside Squircle is opaque black (@android:color/black)
                    Color bgPixel = bmp.GetPixel(40, 40);
                    Assert.Equal(255, bgPixel.A);
                    Assert.Equal(0, bgPixel.R);
                    Assert.Equal(0, bgPixel.G);
                    Assert.Equal(0, bgPixel.B);

                    // Center foreground vector is crisp green
                    Color center = bmp.GetPixel(128, 128);
                    Assert.Equal(255, center.A);
                    Assert.Equal(0x22, center.R);
                    Assert.Equal(0xC5, center.G);
                    Assert.Equal(0x5E, center.B);
                }
            }
        }

        [Fact]
        public void AdaptiveIcon_DefaultSquircleMask_AppliesSafeZoneCropAndAntiAliasedEdges()
        {
            // 108x108 vector with concentric regions:
            // - Outer bleed [0..108]: Blue (#FF0000FF)
            // - Safe zone [18..90] (72/108): Red (#FFFF0000)
            // - Inner center [36..72] (36/108 = 50% of safe zone): Green (#FF00FF00)
            var vec = new BinaryXmlBuilder(utf8: true);
            uint outerPath = vec.AddString("M0,0 L108,0 L108,108 L0,108 Z");
            uint safePath = vec.AddString("M18,18 L90,18 L90,90 L18,90 Z");
            uint innerPath = vec.AddString("M36,36 L72,36 L72,72 L36,72 Z");

            vec.StartElement("vector",
                ("viewportWidth", DATA_TYPE.TYPE_FLOAT, FloatBits(108f)),
                ("viewportHeight", DATA_TYPE.TYPE_FLOAT, FloatBits(108f)));
            vec.StartElement("path",
                ("pathData", DATA_TYPE.TYPE_STRING, outerPath),
                ("fillColor", DATA_TYPE.TYPE_INT_COLOR_ARGB8, 0xFF0000FFu));
            vec.EndElement("path");
            vec.StartElement("path",
                ("pathData", DATA_TYPE.TYPE_STRING, safePath),
                ("fillColor", DATA_TYPE.TYPE_INT_COLOR_ARGB8, 0xFFFF0000u));
            vec.EndElement("path");
            vec.StartElement("path",
                ("pathData", DATA_TYPE.TYPE_STRING, innerPath),
                ("fillColor", DATA_TYPE.TYPE_INT_COLOR_ARGB8, 0xFF00FF00u));
            vec.EndElement("path");
            vec.EndElement("vector");

            var adaptiveXml = new BinaryXmlBuilder(utf8: true);
            uint bgPathStr = adaptiveXml.AddString("res/drawable/ic_zones.xml");
            adaptiveXml.StartElement("adaptive-icon");
            adaptiveXml.StartElement("background", ("drawable", DATA_TYPE.TYPE_STRING, bgPathStr));
            adaptiveXml.EndElement("background");
            adaptiveXml.EndElement("adaptive-icon");

            byte[] manifest = BuildManifest(utf8: true, iconPath: "res/mipmap-anydpi-v26/ic_launcher.xml");
            byte[] apkBytes = ZipFixtureHelper.CreateZip(
                ("AndroidManifest.xml", manifest),
                ("res/mipmap-anydpi-v26/ic_launcher.xml", adaptiveXml.Build()),
                ("res/drawable/ic_zones.xml", vec.Build()));

            using (var reg = new RegistryScope("AdaptiveIconMask"))
            {
                // 1. Default (unset -> Squircle): transparent corners, 72/108 safe-zone crop, anti-aliased edge
                reg.SetString("AdaptiveIconMask", null);
                using (var ms = new MemoryStream(apkBytes))
                using (var reader = new ApkReader(ms))
                using (Bitmap squircleBmp = reader.getIcon(new Size(256, 256)))
                {
                    Assert.NotNull(squircleBmp);
                    Assert.Equal(256, squircleBmp.Width);
                    Assert.Equal(256, squircleBmp.Height);

                    Assert.Equal(0, squircleBmp.GetPixel(0, 0).A);
                    Assert.Equal(0, squircleBmp.GetPixel(255, 255).A);

                    // Left middle (8, 128) maps inside safe zone [18..90] (red), NOT outer bleed (blue)
                    Color edgeMid = squircleBmp.GetPixel(8, 128);
                    Assert.Equal(255, edgeMid.A);
                    Assert.True(edgeMid.R > 200 && edgeMid.B < 50,
                        $"Expected safe-zone red at (8,128), got {edgeMid}");

                    // (72, 128) is 28.1% from left -> inside [36..72] after 72/108 crop (green)
                    Color croppedInner = squircleBmp.GetPixel(72, 128);
                    Assert.Equal(255, croppedInner.A);
                    Assert.True(croppedInner.G > 200 && croppedInner.R < 50,
                        $"Expected cropped inner green at (72,128), got {croppedInner}");

                    // Anti-aliased squircle border must have semi-transparent edge pixels
                    int semiTransparent = 0;
                    for (int y = 0; y < 64; y++)
                    {
                        for (int x = 0; x < 64; x++)
                        {
                            byte a = squircleBmp.GetPixel(x, y).A;
                            if (a > 0 && a < 255)
                                semiTransparent++;
                        }
                    }
                    Assert.True(semiTransparent > 10,
                        $"Expected anti-aliased squircle edge pixels, found {semiTransparent}");
                }

                // 2. "None" mask: uncropped full 108x108 layer (outer bleed blue visible at corner, (72,128) is red)
                reg.SetString("AdaptiveIconMask", "None");
                using (var ms = new MemoryStream(apkBytes))
                using (var reader = new ApkReader(ms))
                using (Bitmap noneBmp = reader.getIcon(new Size(256, 256)))
                {
                    Assert.NotNull(noneBmp);
                    Color corner = noneBmp.GetPixel(4, 4);
                    Assert.Equal(255, corner.A);
                    Assert.True(corner.B > 200 && corner.R < 50,
                        $"Expected uncropped outer bleed blue at (4,4) for None mask, got {corner}");

                    // Uncropped (72, 128) maps to 30.4 in 108vp -> red ring [18..36], not green [36..72]
                    Color uncroppedMid = noneBmp.GetPixel(72, 128);
                    Assert.Equal(255, uncroppedMid.A);
                    Assert.True(uncroppedMid.R > 200 && uncroppedMid.G < 50,
                        $"Expected uncropped red ring at (72,128) for None mask, got {uncroppedMid}");
                }
            }
        }

        [Fact]
        public void AdaptiveIcon_AllSixMaskShapes_ProduceDistinctExpectedGeometry()
        {
            var adaptiveXml = new BinaryXmlBuilder(utf8: true);
            uint bgColor = adaptiveXml.AddString("#FF3366CC");
            adaptiveXml.StartElement("adaptive-icon");
            adaptiveXml.StartElement("background", ("drawable", DATA_TYPE.TYPE_STRING, bgColor));
            adaptiveXml.EndElement("background");
            adaptiveXml.EndElement("adaptive-icon");

            byte[] manifest = BuildManifest(utf8: true, iconPath: "res/mipmap-anydpi-v26/ic_launcher.xml");
            byte[] apkBytes = ZipFixtureHelper.CreateZip(
                ("AndroidManifest.xml", manifest),
                ("res/mipmap-anydpi-v26/ic_launcher.xml", adaptiveXml.Build()));

            Bitmap RenderMask(string maskName, RegistryScope reg)
            {
                reg.SetString("AdaptiveIconMask", maskName);
                using (var ms = new MemoryStream(apkBytes))
                using (var reader = new ApkReader(ms))
                {
                    return reader.getIcon(new Size(256, 256));
                }
            }

            using (var reg = new RegistryScope("AdaptiveIconMask"))
            using (Bitmap squircle = RenderMask("Squircle", reg))
            using (Bitmap rounded = RenderMask("RoundedSquare", reg))
            using (Bitmap circle = RenderMask("Circle", reg))
            using (Bitmap teardrop = RenderMask("Teardrop", reg))
            using (Bitmap square = RenderMask("Square", reg))
            using (Bitmap none = RenderMask("None", reg))
            {
                foreach (Bitmap bmp in new[] { squircle, rounded, circle, teardrop, square, none })
                {
                    Assert.NotNull(bmp);
                    Assert.Equal(256, bmp.Width);
                    Assert.Equal(256, bmp.Height);
                    Color center = bmp.GetPixel(128, 128);
                    Assert.Equal(255, center.A);
                    Assert.Equal(0x33, center.R);
                    Assert.Equal(0x66, center.G);
                    Assert.Equal(0xCC, center.B);
                }

                // Square and None have fully opaque corners
                Assert.Equal(255, square.GetPixel(2, 2).A);
                Assert.Equal(255, none.GetPixel(2, 2).A);

                // Curved masks have transparent outer corners at (10, 10)
                Assert.Equal(0, squircle.GetPixel(10, 10).A);
                Assert.Equal(0, rounded.GetPixel(10, 10).A);
                Assert.Equal(0, circle.GetPixel(10, 10).A);
                Assert.Equal(0, teardrop.GetPixel(10, 10).A);

                // RoundedSquare (~22% corner radius, diag cutoff ~16.5px) is opaque at (22, 22),
                // whereas Squircle (diag cutoff ~25.6px) and Circle (diag cutoff ~37.5px) are transparent at (22, 22)
                Assert.Equal(255, rounded.GetPixel(22, 22).A);
                Assert.Equal(0, squircle.GetPixel(22, 22).A);
                Assert.Equal(0, circle.GetPixel(22, 22).A);

                // Squircle is opaque at (30, 30), whereas Circle is still transparent at (30, 30)
                Assert.Equal(255, squircle.GetPixel(30, 30).A);
                Assert.Equal(0, circle.GetPixel(30, 30).A);

                // Teardrop asymmetry: circular top-left is transparent at (30, 30),
                // while sharper bottom-right (14% radius) is opaque at mirrored (226, 226)
                Assert.Equal(0, teardrop.GetPixel(30, 30).A);
                Assert.Equal(255, teardrop.GetPixel(226, 226).A);
            }
        }

        [Fact]
        public void AdaptiveIcon_UnmappedFrameworkBackground_SkipsBadLayerAndRendersValidForeground()
        {
            const uint UnmappedFrameworkRes = 0x01069999u;

            var fgVector = new BinaryXmlBuilder(utf8: true);
            uint fgPath = fgVector.AddString("M34,34 L74,34 L74,74 L34,74 Z");
            fgVector.StartElement("vector",
                ("viewportWidth", DATA_TYPE.TYPE_FLOAT, FloatBits(108f)),
                ("viewportHeight", DATA_TYPE.TYPE_FLOAT, FloatBits(108f)));
            fgVector.StartElement("path",
                ("pathData", DATA_TYPE.TYPE_STRING, fgPath),
                ("fillColor", DATA_TYPE.TYPE_INT_COLOR_ARGB8, 0xFF00AAFFu));
            fgVector.EndElement("path");
            fgVector.EndElement("vector");

            var adaptiveXml = new BinaryXmlBuilder(utf8: true);
            uint fgPathStr = adaptiveXml.AddString("res/drawable/ic_fg_ok.xml");
            adaptiveXml.StartElement("adaptive-icon");
            adaptiveXml.StartElement("background", ("drawable", DATA_TYPE.TYPE_REFERENCE, UnmappedFrameworkRes));
            adaptiveXml.EndElement("background");
            adaptiveXml.StartElement("foreground", ("drawable", DATA_TYPE.TYPE_STRING, fgPathStr));
            adaptiveXml.EndElement("foreground");
            adaptiveXml.EndElement("adaptive-icon");

            byte[] manifest = BuildManifest(utf8: true, iconPath: "res/mipmap-anydpi-v26/ic_launcher.xml");
            byte[] apkBytes = ZipFixtureHelper.CreateZip(
                ("AndroidManifest.xml", manifest),
                ("res/mipmap-anydpi-v26/ic_launcher.xml", adaptiveXml.Build()),
                ("res/drawable/ic_fg_ok.xml", fgVector.Build()));

            using (var ms = new MemoryStream(apkBytes))
            using (var reader = new ApkReader(ms))
            using (Bitmap bmp = reader.getIcon(new Size(128, 128)))
            {
                Assert.NotNull(bmp);
                Assert.Equal(128, bmp.Width);
                Assert.Equal(128, bmp.Height);

                // Unmapped background was skipped gracefully (corner remains transparent)
                Assert.Equal(0, bmp.GetPixel(4, 4).A);

                // Foreground layer still rendered cleanly
                Color center = bmp.GetPixel(64, 64);
                Assert.Equal(255, center.A);
                Assert.Equal(0x00, center.R);
                Assert.Equal(0xAA, center.G);
                Assert.Equal(0xFF, center.B);
            }
        }

        [Fact]
        public void AdaptiveIcon_ArscColorResourcesRgb8AndArgb8_ResolveAsHexAndPaintProperly()
        {
            var arsc = new ArscBuilder(packageId: 0x7F, utf8: true);
            arsc.AddGlobalString("placeholder");
            arsc.AddTypeChunk(typeId: 3, density: 0,
                (DATA_TYPE.TYPE_INT_COLOR_RGB8, 0x00123456u),
                (DATA_TYPE.TYPE_INT_COLOR_ARGB8, 0x80FF0000u));

            var rgb8Adaptive = new BinaryXmlBuilder(utf8: true);
            rgb8Adaptive.StartElement("adaptive-icon");
            rgb8Adaptive.StartElement("background", ("drawable", DATA_TYPE.TYPE_REFERENCE, 0x7F030000u));
            rgb8Adaptive.EndElement("background");
            rgb8Adaptive.EndElement("adaptive-icon");

            var argb8Adaptive = new BinaryXmlBuilder(utf8: true);
            argb8Adaptive.StartElement("adaptive-icon");
            argb8Adaptive.StartElement("background", ("drawable", DATA_TYPE.TYPE_REFERENCE, 0x7F030001u));
            argb8Adaptive.EndElement("background");
            argb8Adaptive.EndElement("adaptive-icon");

            byte[] manifest = BuildManifest(utf8: true, iconPath: "res/drawable/ic_rgb8.xml");
            byte[] apkBytes = ZipFixtureHelper.CreateZip(
                ("AndroidManifest.xml", manifest),
                ("resources.arsc", arsc.Build()),
                ("res/drawable/ic_rgb8.xml", rgb8Adaptive.Build()),
                ("res/drawable/ic_argb8.xml", argb8Adaptive.Build()));

            using (var ms = new MemoryStream(apkBytes))
            using (var reader = new ApkReader(ms))
            {
                XmlDocument rgb8Doc = reader.ExtractCompressedXml("res/drawable/ic_rgb8.xml");
                XmlElement rgb8Bg = (XmlElement)rgb8Doc.SelectSingleNode("/adaptive-icon/background");
                Assert.NotNull(rgb8Bg);
                Assert.Equal("#FF123456", rgb8Bg.GetAttribute("drawable"));

                using (Bitmap rgb8Bmp = reader.getImage("res/drawable/ic_rgb8.xml", new Size(64, 64)))
                {
                    Assert.NotNull(rgb8Bmp);
                    Color px = rgb8Bmp.GetPixel(32, 32);
                    Assert.Equal(255, px.A);
                    Assert.Equal(0x12, px.R);
                    Assert.Equal(0x34, px.G);
                    Assert.Equal(0x56, px.B);
                }

                XmlDocument argb8Doc = reader.ExtractCompressedXml("res/drawable/ic_argb8.xml");
                XmlElement argb8Bg = (XmlElement)argb8Doc.SelectSingleNode("/adaptive-icon/background");
                Assert.NotNull(argb8Bg);
                Assert.Equal("#80FF0000", argb8Bg.GetAttribute("drawable"));

                using (Bitmap argb8Bmp = reader.getImage("res/drawable/ic_argb8.xml", new Size(64, 64)))
                {
                    Assert.NotNull(argb8Bmp);
                    Color px = argb8Bmp.GetPixel(32, 32);
                    Assert.InRange(px.A, 0x7E, 0x82);
                    Assert.True(px.R > 240 && px.G == 0 && px.B == 0,
                        $"Expected semi-transparent red from ARGB8 resource, got {px}");
                }
            }
        }

        [DllImport("libwebp_x64.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "WebPGetDecoderVersion")]
        private static extern int WebPGetDecoderVersionX64();

        [DllImport("libwebp_x86.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "WebPGetDecoderVersion")]
        private static extern int WebPGetDecoderVersionX86();

        [Fact]
        public void WebP_NativeDecoderVersion_IsPatchedAgainstCve20234863()
        {
            int version = IntPtr.Size == 8 ? WebPGetDecoderVersionX64() : WebPGetDecoderVersionX86();
            // Version is encoded as (major << 16) | (minor << 8) | revision; CVE-2023-4863 was fixed in 1.3.2 (0x010302)
            Assert.True(version >= 0x010302,
                $"Bundled libwebp version 0x{version:X6} is older than 1.3.2 (0x010302) and vulnerable to CVE-2023-4863.");
        }

        [Fact]
        public void ApkReader_WebPIcon_DecodesCleanly()
        {
            // Minimal valid 4x4 lossless VP8L WebP image (solid ARGB #FF10DD20)
            byte[] webpBytes = new byte[]
            {
                0x52, 0x49, 0x46, 0x46, 0x1E, 0x00, 0x00, 0x00,
                0x57, 0x45, 0x42, 0x50, 0x56, 0x50, 0x38, 0x4C,
                0x11, 0x00, 0x00, 0x00, 0x2F, 0x03, 0xC0, 0x00,
                0x00, 0x07, 0xD0, 0xEE, 0x42, 0x14, 0xA4, 0xFF,
                0x81, 0x88, 0xE8, 0x7F, 0x00, 0x00
            };

            byte[] manifest = BuildManifest(utf8: true, iconPath: "res/mipmap-xxxhdpi/ic_launcher.webp");
            byte[] apkBytes = ZipFixtureHelper.CreateZip(
                ("AndroidManifest.xml", manifest),
                ("res/mipmap-xxxhdpi/ic_launcher.webp", webpBytes));

            using (var ms = new MemoryStream(apkBytes))
            using (var reader = new ApkReader(ms))
            using (Bitmap icon = reader.getIcon(new Size(64, 64)))
            {
                Assert.NotNull(icon);
                Assert.Equal(64, icon.Width);
                Assert.Equal(64, icon.Height);
                Color center = icon.GetPixel(32, 32);
                Assert.Equal(255, center.A);
                Assert.True(center.G > 180 && center.R < 50 && center.B < 60,
                    $"Expected decoded green WebP pixel (#FF10DD20), got {center}");
            }
        }
    }
}
