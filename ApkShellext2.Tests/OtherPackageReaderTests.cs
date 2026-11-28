using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using Xunit;

namespace ApkShellext2.Tests
{
    public class OtherPackageReaderTests
    {
        private static byte[] CreateSyntheticAppx(
            string displayName,
            string packageName,
            string version,
            string publisher,
            string logoPath,
            bool includePhoneIdentity,
            params (string Name, byte[] Content)[] extraEntries)
        {
            string phoneIdentityXml = includePhoneIdentity
                ? "  <mp:PhoneIdentity PhoneProductId=\"11111111-2222-3333-4444-555555555555\" PhonePublisherId=\"00000000-0000-0000-0000-000000000000\" />\n"
                : "";

            string manifestXml =
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
                "<Package xmlns=\"http://schemas.microsoft.com/appx/manifest/foundation/windows10\"\n" +
                "         xmlns:mp=\"http://schemas.microsoft.com/appx/2014/phone/manifest\">\n" +
                $"  <Identity Name=\"{packageName}\" Publisher=\"{publisher}\" Version=\"{version}\" />\n" +
                phoneIdentityXml +
                "  <Properties>\n" +
                $"    <DisplayName>{displayName}</DisplayName>\n" +
                $"    <Logo>{logoPath}</Logo>\n" +
                "  </Properties>\n" +
                "</Package>";

            var entries = new (string Name, byte[] Content)[extraEntries.Length + 1];
            entries[0] = ("AppxManifest.xml", Encoding.UTF8.GetBytes(manifestXml));
            Array.Copy(extraEntries, 0, entries, 1, extraEntries.Length);
            return ZipFixtureHelper.CreateZip(entries);
        }

        [Theory]
        [InlineData("<Package Type=\"resource\" Version=\"1.0.0.0\" FileName=\"res_en.appx\" />")]
        [InlineData("")]
        public void AppxBundleReader_NoApplicationPackage_ThrowsPromptlyWithoutInfiniteLoop(string packagesInnerXml)
        {
            string bundleManifest =
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
                "<Bundle xmlns=\"http://schemas.microsoft.com/appx/2013/bundle\">\n" +
                "  <Packages>\n" +
                $"    {packagesInnerXml}\n" +
                "  </Packages>\n" +
                "</Bundle>";

            byte[] bundleBytes = ZipFixtureHelper.CreateZip(
                ("AppxMetadata/AppxBundleManifest.xml", Encoding.UTF8.GetBytes(bundleManifest)));

            using (var tmp = new TempDirectory())
            {
                string path = tmp.WriteFile("no_app.appxbundle", bundleBytes);
                var sw = Stopwatch.StartNew();
                Assert.Throws<Exception>(() =>
                {
                    using (new AppxBundleReader(path)) { }
                });
                sw.Stop();
                Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"AppxBundleReader took {sw.Elapsed}");

                // File handle must not leak on constructor failure
                File.Delete(path);
                Assert.False(File.Exists(path));
            }
        }

        [Fact]
        public void AppxBundleReader_ValidBundleWithNestedModernAppx_ReadsMetadataAndIcon()
        {
            byte[] nestedAppx = CreateSyntheticAppx(
                displayName: "Bundle Sample App",
                packageName: "Contoso.BundleSample",
                version: "4.2.0.0",
                publisher: "CN=Contoso Corp, O=Contoso, C=US",
                logoPath: @"Assets\StoreLogo.png",
                includePhoneIdentity: false,
                ("Assets/StoreLogo.png", ZipFixtureHelper.CreateSolidPng(50, 50, Color.CornflowerBlue)));

            string bundleManifest =
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
                "<Bundle xmlns=\"http://schemas.microsoft.com/appx/2013/bundle\">\n" +
                "  <Packages>\n" +
                "    <Package Type=\"resource\" Version=\"4.2.0.0\" FileName=\"scale200.appx\" />\n" +
                "    <Package Type=\"application\" Version=\"4.2.0.0\" FileName=\"MainApp_x64.appx\" />\n" +
                "  </Packages>\n" +
                "</Bundle>";

            byte[] bundleBytes = ZipFixtureHelper.CreateZip(
                ("AppxMetadata/AppxBundleManifest.xml", Encoding.UTF8.GetBytes(bundleManifest)),
                ("MainApp_x64.appx", nestedAppx));

            using (var tmp = new TempDirectory())
            {
                string path = tmp.WriteFile("valid.appxbundle", bundleBytes);
                Bitmap detachedIcon;
                using (var reader = new AppxBundleReader(path))
                {
                    Assert.Equal(AppPackageReader.AppType.WindowsPhoneAppBundle, reader.Type);
                    Assert.Equal("Bundle Sample App", reader.AppName);
                    Assert.Equal("Contoso.BundleSample", reader.PackageName);
                    Assert.Equal("4.2.0.0", reader.Version);
                    Assert.Equal("Contoso Corp", reader.Publisher);
                    Assert.Equal("", reader.AppID);
                    detachedIcon = reader.Icon;
                }

                // Detached icon remains usable and temp file can be deleted after Dispose
                using (detachedIcon)
                {
                    Assert.NotNull(detachedIcon);
                    Assert.Equal(50, detachedIcon.Width);
                    Assert.Equal(50, detachedIcon.Height);
                    Assert.Equal(255, detachedIcon.GetPixel(25, 25).A);
                }

                File.Delete(path);
                Assert.False(File.Exists(path));
            }
        }

        [Fact]
        public void AppxReader_WithoutPhoneIdentityAndRegexMetacharLogo_MatchesHighestScaleAndDetachesBitmap()
        {
            byte[] scale100Png = ZipFixtureHelper.CreateSolidPng(24, 24, Color.Red);
            byte[] scale200Png = ZipFixtureHelper.CreateSolidPng(48, 48, Color.FromArgb(255, 10, 200, 30));

            byte[] appxBytes = CreateSyntheticAppx(
                displayName: "Modern Win11 App",
                packageName: "Acme.ModernApp",
                version: "1.2.3.4",
                publisher: "CN=Acme Publishing, L=Seattle",
                logoPath: @"Assets\app+(1)[test].png",
                includePhoneIdentity: false,
                ("Assets/app+(1)[test].scale-100.png", scale100Png),
                ("Assets/app+(1)[test].scale-200.png", scale200Png));

            Bitmap icon;
            using (var ms = new MemoryStream(appxBytes))
            using (var reader = new AppxReader(ms))
            {
                Assert.Equal(AppPackageReader.AppType.WindowsPhoneApp, reader.Type);
                Assert.Equal("Modern Win11 App", reader.AppName);
                Assert.Equal("Acme.ModernApp", reader.PackageName);
                Assert.Equal("1.2.3.4", reader.Version);
                Assert.Equal("Acme Publishing", reader.Publisher);
                Assert.Equal("", reader.AppID);

                icon = reader.Icon;
            }

            // Reader is now disposed — verify returned Bitmap is fully detached and usable
            using (icon)
            {
                Assert.NotNull(icon);
                Assert.Equal(48, icon.Width);
                Assert.Equal(48, icon.Height);
                Color center = icon.GetPixel(24, 24);
                Assert.Equal(255, center.A);
                Assert.True(center.G > 180 && center.R < 50, $"Expected scale-200 green PNG, got {center}");
            }
        }

        [Fact]
        public void IpaReader_SyntheticIpaWithPlistsAndPngIcon_ReadsAllFieldsAndDetachesBitmap()
        {
            string infoPlist =
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
                "<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\n" +
                "<plist version=\"1.0\">\n" +
                "<dict>\n" +
                "  <key>CFBundleDisplayName</key>\n" +
                "  <string>Pocket Runner</string>\n" +
                "  <key>CFBundleIdentifier</key>\n" +
                "  <string>com.studio.pocketrunner</string>\n" +
                "  <key>CFBundleShortVersionString</key>\n" +
                "  <string>2.4.0</string>\n" +
                "  <key>CFBundleVersion</key>\n" +
                "  <string>2401</string>\n" +
                "  <key>CFBundleIcons</key>\n" +
                "  <dict>\n" +
                "    <key>CFBundlePrimaryIcon</key>\n" +
                "    <dict>\n" +
                "      <key>CFBundleIconFiles</key>\n" +
                "      <array>\n" +
                "        <string>AppIcon60x60</string>\n" +
                "      </array>\n" +
                "    </dict>\n" +
                "  </dict>\n" +
                "</dict>\n" +
                "</plist>";

            string itunesMetadataPlist =
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
                "<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\n" +
                "<plist version=\"1.0\">\n" +
                "<dict>\n" +
                "  <key>copyright</key>\n" +
                "  <string>Copyright 2026 Studio Inc.</string>\n" +
                "  <key>itemId</key>\n" +
                "  <integer>987654321</integer>\n" +
                "</dict>\n" +
                "</plist>";

            byte[] iconPng = ZipFixtureHelper.CreateSolidPng(60, 60, Color.OrangeRed);
            byte[] ipaBytes = ZipFixtureHelper.CreateZip(
                ("Payload/PocketRunner.app/Info.plist", Encoding.UTF8.GetBytes(infoPlist)),
                ("Payload/PocketRunner.app/AppIcon60x60@2x.png", iconPng),
                ("iTunesMetadata.plist", Encoding.UTF8.GetBytes(itunesMetadataPlist)));

            using (var tmp = new TempDirectory())
            {
                string ipaPath = tmp.WriteFile("pocket.ipa", ipaBytes);
                Bitmap detachedIcon;
                using (var reader = new IpaReader(ipaPath))
                {
                    Assert.Equal(AppPackageReader.AppType.iOSApp, reader.Type);
                    Assert.Equal("Pocket Runner", reader.AppName);
                    Assert.Equal("com.studio.pocketrunner", reader.PackageName);
                    Assert.Equal("2.4.0", reader.Version);
                    Assert.Equal("2401", reader.Revision);
                    Assert.Equal("Copyright 2026 Studio Inc.", reader.Publisher);
                    Assert.Equal("987654321", reader.AppID);
                    detachedIcon = reader.Icon;
                }

                // Detached bitmap must survive Dispose, and file must be deletable
                using (detachedIcon)
                {
                    Assert.NotNull(detachedIcon);
                    Assert.Equal(60, detachedIcon.Width);
                    Assert.Equal(60, detachedIcon.Height);
                    Color pixel = detachedIcon.GetPixel(30, 30);
                    Assert.Equal(255, pixel.A);
                    Assert.True(pixel.R > 200, $"Expected orange-red pixel, got {pixel}");
                }

                File.Delete(ipaPath);
                Assert.False(File.Exists(ipaPath));
            }
        }

        [Fact]
        public void IpaReader_SelectsHighestResolutionPngAcrossIphoneAndIpadIcons()
        {
            string infoPlist =
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
                "<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\n" +
                "<plist version=\"1.0\">\n" +
                "<dict>\n" +
                "  <key>CFBundleDisplayName</key>\n" +
                "  <string>Multi Icon App</string>\n" +
                "  <key>CFBundleIdentifier</key>\n" +
                "  <string>com.studio.multiicon</string>\n" +
                "  <key>CFBundleShortVersionString</key>\n" +
                "  <string>1.77</string>\n" +
                "  <key>CFBundleIcons</key>\n" +
                "  <dict>\n" +
                "    <key>CFBundlePrimaryIcon</key>\n" +
                "    <dict>\n" +
                "      <key>CFBundleIconFiles</key>\n" +
                "      <array>\n" +
                "        <string>AppIcon60x60</string>\n" +
                "      </array>\n" +
                "    </dict>\n" +
                "  </dict>\n" +
                "  <key>CFBundleIcons~ipad</key>\n" +
                "  <dict>\n" +
                "    <key>CFBundlePrimaryIcon</key>\n" +
                "    <dict>\n" +
                "      <key>CFBundleIconFiles</key>\n" +
                "      <array>\n" +
                "        <string>AppIcon76x76</string>\n" +
                "      </array>\n" +
                "    </dict>\n" +
                "  </dict>\n" +
                "</dict>\n" +
                "</plist>";

            byte[] smallIconPng = ZipFixtureHelper.CreateSolidPng(60, 60, Color.Red);
            byte[] largeIpadIconPng = ZipFixtureHelper.CreateSolidPng(152, 152, Color.LimeGreen);

            byte[] ipaBytes = ZipFixtureHelper.CreateZip(
                ("Payload/MultiIcon.app/Info.plist", Encoding.UTF8.GetBytes(infoPlist)),
                ("Payload/MultiIcon.app/AppIcon60x60@2x.png", smallIconPng),
                ("Payload/MultiIcon.app/AppIcon76x76@2x~ipad.png", largeIpadIconPng));

            using (var ms = new MemoryStream(ipaBytes))
            using (var reader = new IpaReader(ms))
            using (Bitmap icon = reader.Icon)
            {
                Assert.NotNull(icon);
                Assert.Equal(152, icon.Width);
                Assert.Equal(152, icon.Height);
                Color center = icon.GetPixel(76, 76);
                Assert.Equal(255, center.A);
                Assert.True(center.G > 180 && center.R < 80,
                    $"Expected highest-resolution 152x152 green iPad icon, got {center}");
            }
        }

        [Theory]
        [InlineData("app.apk", AppPackageReader.AppType.AndroidApp)]
        [InlineData("APP.APK", AppPackageReader.AppType.AndroidApp)]
        [InlineData("app.ipa", AppPackageReader.AppType.iOSApp)]
        [InlineData("APP.IPA", AppPackageReader.AppType.iOSApp)]
        [InlineData("app.appx", AppPackageReader.AppType.WindowsPhoneApp)]
        [InlineData("APP.APPX", AppPackageReader.AppType.WindowsPhoneApp)]
        [InlineData("app.appxbundle", AppPackageReader.AppType.WindowsPhoneAppBundle)]
        [InlineData("APP.APPXBUNDLE", AppPackageReader.AppType.WindowsPhoneAppBundle)]
        public void GetAppType_IsCaseInsensitive(string fileName, AppPackageReader.AppType expected)
        {
            Assert.Equal(expected, AppPackageReader.getAppType(fileName));
        }

        [Fact]
        public void GetAppType_UnsupportedExtension_ThrowsNotSupportedException()
        {
            Assert.Throws<NotSupportedException>(() => AppPackageReader.getAppType("archive.zip"));
        }
    }
}
