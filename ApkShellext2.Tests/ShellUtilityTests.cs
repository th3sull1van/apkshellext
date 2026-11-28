using ApkQuickReader;
using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using Xunit;

namespace ApkShellext2.Tests
{
    [Collection("RegistrySettings")]
    public class ShellUtilityTests
    {
        private sealed class FakePackageReader : AppPackageReader
        {
            public FakePackageReader(
                string fileName,
                AppType type,
                string appName,
                string packageName,
                string version,
                string revision,
                string publisher,
                string appId)
            {
                FileName = fileName;
                Type = type;
                AppName = appName;
                PackageName = packageName;
                Version = version;
                Revision = revision;
                Publisher = publisher;
                AppID = appId;
            }

            public override AppType Type { get; }
            public override string AppName { get; }
            public override string PackageName { get; }
            public override string Version { get; }
            public override string Revision { get; }
            public override string Publisher { get; }
            public override string AppID { get; }
        }

        [Fact]
        public void NonLocalizeResources_LoadsBitmapsAndStringsAtRuntimeOnNet48()
        {
            Assembly asm = typeof(Utility).Assembly;
            Type resType = asm.GetType("ApkShellext2.Properties.NonLocalizeResources", throwOnError: true);

            object GetProp(string name)
            {
                PropertyInfo prop = resType.GetProperty(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                Assert.NotNull(prop);
                return prop.GetValue(null);
            }

            using (Bitmap logo = GetProp("logo") as Bitmap)
            using (Bitmap iconAndroid = GetProp("iconAndroid") as Bitmap)
            using (Bitmap appTypeAndroid = Utility.AppTypeIcon(AppPackageReader.AppType.AndroidApp))
            {
                Assert.NotNull(logo);
                Assert.True(logo.Width > 0 && logo.Height > 0);
                Assert.NotNull(iconAndroid);
                Assert.True(iconAndroid.Width > 0 && iconAndroid.Height > 0);
                Assert.NotNull(appTypeAndroid);
                Assert.True(appTypeAndroid.Width > 0 && appTypeAndroid.Height > 0);
            }

            string urlGooglePlay = GetProp("urlGooglePlay") as string;
            string urlMicrosoftStore = GetProp("urlMicrosoftStore") as string;
            string urlApkMirror = GetProp("urlApkMirror") as string;
            string cmdClearCache = GetProp("cmdClearCache") as string;

            Assert.StartsWith("https://", urlGooglePlay);
            Assert.StartsWith("https://", urlMicrosoftStore);
            Assert.StartsWith("https://", urlApkMirror);
            Assert.Contains("%LOCALAPPDATA%", cmdClearCache);
        }

        [Fact]
        public void BitmapToIcon_200Iterations_DisposesCleanlyWithoutLeakingHicon()
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Teal);
                }

                for (int i = 0; i < 200; i++)
                {
                    using (Icon icon = Utility.BitmapToIcon(bmp))
                    {
                        Assert.NotNull(icon);
                        Assert.Equal(32, icon.Width);
                        Assert.Equal(32, icon.Height);
                    }
                }
            }

            Assert.Null(Utility.BitmapToIcon(null));
        }

        [Fact]
        public void Localize_DoesNotMutateThreadCurrentCulture()
        {
            CultureInfo originalCulture = Thread.CurrentThread.CurrentCulture;
            CultureInfo originalUiCulture = Thread.CurrentThread.CurrentUICulture;

            try
            {
                var hostCulture = new CultureInfo("pt-BR");
                Thread.CurrentThread.CurrentCulture = hostCulture;
                Thread.CurrentThread.CurrentUICulture = hostCulture;

                using (var reg = new RegistryScope("Language"))
                {
                    reg.SetString("Language", "en-US");
                    Utility.Localize();
                    Assert.Equal("pt-BR", Thread.CurrentThread.CurrentCulture.Name);
                    Assert.Equal("pt-BR", Thread.CurrentThread.CurrentUICulture.Name);

                    reg.SetString("Language", "de-DE");
                    Utility.Localize();
                    Assert.Equal("pt-BR", Thread.CurrentThread.CurrentCulture.Name);
                    Assert.Equal("pt-BR", Thread.CurrentThread.CurrentUICulture.Name);
                }
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = originalCulture;
                Thread.CurrentThread.CurrentUICulture = originalUiCulture;
            }
        }

        [Theory]
        [InlineData("en-US")]
        [InlineData("pt-BR")]
        [InlineData("de-DE")]
        public void NewVersionAvailible_HandlesValidAndInvalidVersionsAcrossCultures(string cultureName)
        {
            CultureInfo originalCulture = Thread.CurrentThread.CurrentCulture;
            Version currentVersion = typeof(Utility).Assembly.GetName().Version;

            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo(cultureName);

                using (var reg = new RegistryScope("LatestVersion"))
                {
                    reg.SetString("LatestVersion", "99.0.0.0");
                    Assert.True(Utility.NewVersionAvailible());

                    reg.SetString("LatestVersion", currentVersion.ToString());
                    Assert.False(Utility.NewVersionAvailible());

                    reg.SetString("LatestVersion", "0.0.0.1");
                    Assert.False(Utility.NewVersionAvailible());

                    foreach (string invalid in new[] { "<html>404</html>", "", "abc", "not.a.version", "1.2.3.4.5" })
                    {
                        reg.SetString("LatestVersion", invalid);
                        Assert.False(Utility.NewVersionAvailible());
                    }
                }
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = originalCulture;
            }
        }

        [Fact]
        public void ReplaceVariables_ReplacesStandardVariablesAndApkAttributes()
        {
            // 1. Test all general variables + AppID on non-APK reader
            var iosReader = new FakePackageReader(
                fileName: "dummy.ipa",
                type: AppPackageReader.AppType.iOSApp,
                appName: "MyApp",
                packageName: "com.acme.myapp",
                version: "1.2.3",
                revision: "45",
                publisher: "Acme Corp",
                appId: "99887766");

            string iosResult = ApkContextMenu.ReplaceVariables(
                "%AppName%|%Package%|%Version%|%Revision%|%Publisher%|%OS%|%Debuggable%|%AppID%",
                iosReader);
            Assert.Equal("MyApp|com.acme.myapp|1.2.3|45|Acme Corp|iOS||99887766", iosResult);

            // 2. Test Android-specific %OS%, %Debuggable%, and %Attr(tag,attr)% on synthetic APK
            var xml = new BinaryXmlBuilder(utf8: true);
            uint pkgIdx = xml.AddString("com.demo.tools");
            uint verIdx = xml.AddString("5.0");
            uint lblIdx = xml.AddString("Demo Tools");
            xml.StartElement("manifest",
                ("package", DATA_TYPE.TYPE_STRING, pkgIdx),
                ("versionName", DATA_TYPE.TYPE_STRING, verIdx),
                ("versionCode", DATA_TYPE.TYPE_INT_DEC, 50u));
            xml.StartElement("application",
                ("label", DATA_TYPE.TYPE_STRING, lblIdx),
                ("debuggable", DATA_TYPE.TYPE_INT_BOOLEAN, 0xFFFFFFFFu));
            xml.EndElement("application");
            xml.EndElement("manifest");

            byte[] apkBytes = ZipFixtureHelper.CreateZip(("AndroidManifest.xml", xml.Build()));
            using (var ms = new MemoryStream(apkBytes))
            using (var apkReader = new ApkReader(ms))
            {
                string apkResult = ApkContextMenu.ReplaceVariables(
                    "%AppName%|%Package%|%Version%|%Revision%|%Publisher%|%OS%|%Debuggable%|%Attr(manifest,package)%",
                    apkReader);
                Assert.Equal("Demo Tools|com.demo.tools|5.0|50|com.demo|Android|Debug|com.demo.tools", apkResult);
            }
        }

        [Fact]
        public void GetNewFileName_SanitizesInvalidCharsPreservesHyphenHandlesSpacesReservedNamesAndUppercaseExt()
        {
            MethodInfo getNewFileName = typeof(ApkContextMenu).GetMethod(
                "getNewFileName",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(getNewFileName);

            var menu = new ApkContextMenu();

            byte[] BuildSimpleApk(string appName, string version)
            {
                var xml = new BinaryXmlBuilder(utf8: true);
                uint pkgIdx = xml.AddString("com.test.rename");
                uint verIdx = xml.AddString(version);
                uint lblIdx = xml.AddString(appName);
                xml.StartElement("manifest",
                    ("package", DATA_TYPE.TYPE_STRING, pkgIdx),
                    ("versionName", DATA_TYPE.TYPE_STRING, verIdx));
                xml.StartElement("application",
                    ("label", DATA_TYPE.TYPE_STRING, lblIdx));
                xml.EndElement("application");
                xml.EndElement("manifest");
                return ZipFixtureHelper.CreateZip(("AndroidManifest.xml", xml.Build()));
            }

            using (var tmp = new TempDirectory())
            using (var reg = new RegistryScope("RenamePattern", "ReplaceSpace", "ReplaceSpaceChar"))
            {
                // 1. Preserves '-', removes invalid/control chars, respects ReplaceSpaceChar, preserves .APK uppercase
                string apkPath1 = tmp.WriteFile("ORIGINAL.APK", BuildSimpleApk("My-App:Beta*\x01 Test", "1.0-rc1"));
                reg.SetString("RenamePattern", "%AppName%_%Version%");
                reg.SetString("ReplaceSpace", "True");
                reg.SetString("ReplaceSpaceChar", "-");

                string renamed1 = (string)getNewFileName.Invoke(menu, new object[] { apkPath1 });
                Assert.Equal(Path.Combine(tmp.Path, "My-AppBeta-Test_1.0-rc1.APK"), renamed1);

                // 2. Guards Windows reserved device names (CON, NUL)
                foreach (string reserved in new[] { "CON", "NUL" })
                {
                    string reservedPath = tmp.WriteFile(reserved + "_src.apk", BuildSimpleApk(reserved, "1.0"));
                    reg.SetString("RenamePattern", "%AppName%");
                    reg.SetString("ReplaceSpace", "False");

                    string renamedReserved = (string)getNewFileName.Invoke(menu, new object[] { reservedPath });
                    Assert.Equal(Path.Combine(tmp.Path, "_" + reserved + ".apk"), renamedReserved);
                }
            }
        }

        [Fact]
        public void AssemblyComVisibilityAndStrongNameSigning_AreConfiguredCorrectly()
        {
            Assembly asm = typeof(Utility).Assembly;

            // Assembly-level [assembly: ComVisible(false)]
            ComVisibleAttribute asmComVisible = asm.GetCustomAttribute<ComVisibleAttribute>();
            Assert.NotNull(asmComVisible);
            Assert.False(asmComVisible.Value);

            // All 4 shell handlers explicitly marked [ComVisible(true)]
            Type[] handlerTypes =
            {
                typeof(ApkIconHandler),
                typeof(ApkThumbnailHandler),
                typeof(ApkInfoTipHandler),
                typeof(ApkContextMenu)
            };

            foreach (Type handlerType in handlerTypes)
            {
                ComVisibleAttribute attr = handlerType.GetCustomAttribute<ComVisibleAttribute>(inherit: false);
                Assert.NotNull(attr);
                Assert.True(attr.Value, $"{handlerType.Name} must have [ComVisible(true)]");
            }

            // Strong-name public key token must be non-empty
            byte[] publicKeyToken = asm.GetName().GetPublicKeyToken();
            Assert.NotNull(publicKeyToken);
            Assert.NotEmpty(publicKeyToken);
        }
    }
}
