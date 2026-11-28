using Microsoft.Win32;
using SharpShell.Attributes;
using SharpShell.Diagnostics;
using SharpShell.SharpThumbnailHandler;
using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using SharpShell.Extensions;
using SharpShell.ServerRegistration;
using System.IO;
using ApkShellext2.Properties;
using ApkQuickReader;
using System.Configuration;

namespace ApkShellext2 {
    [Guid("d747c5a7-2f66-4b7d-8301-8531838e4ed3")]
    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.None)]
    [COMServerAssociation(AssociationType.ClassOfExtension, ".apk")]
    public class ApkThumbnailHandler : SharpThumbnailHandler {
        protected override Bitmap GetThumbnailImage(uint width) {
            if (Utility.GetSetting("EnableThumbnail") != "True") {
                return null;
            }

            Bitmap rawIcon = null;
            try {
                int outputSize = Math.Max(1, (int)width);
                using (AppPackageReader reader = new ApkReader(SelectedItemStream)) {
                    Log("Reading stream from " + reader.AppName);
                    rawIcon = reader.getIcon(new Size(outputSize, outputSize));
                }

                if (rawIcon == null)
                    throw new Exception("Cannot find Icon from Stream, draw default");

                if (rawIcon.Height < outputSize &&
                    Utility.GetSetting("StretchThumbnail", "True") != "True")
                    outputSize = rawIcon.Height;

                Log("Got icon, preparing thumbnail...");
                if (Utility.GetSetting("ShowOverLayIcon") == "True") {
                    Log("Draw overlay");
                    using (Bitmap overlay = Utility.AppTypeIcon(AppPackageReader.AppType.AndroidApp)) {
                        if (overlay != null) {
                            Bitmap combined = Utility.CombineBitmap(rawIcon,
                                overlay,
                                new Rectangle(0, 0, outputSize, outputSize),
                                new Rectangle(0, outputSize / 2, outputSize / 2, outputSize / 2),
                                new Size(outputSize, outputSize));
                            rawIcon.Dispose();
                            rawIcon = null;
                            return combined;
                        }
                    }
                }

                if (rawIcon.Width == outputSize && rawIcon.Height == outputSize) {
                    Bitmap result = rawIcon;
                    rawIcon = null;
                    return result;
                }

                Bitmap resized = Utility.ResizeBitmap(rawIcon, outputSize);
                rawIcon.Dispose();
                rawIcon = null;
                return resized;
            } catch (Exception ex) {
                if (rawIcon != null) {
                    rawIcon.Dispose();
                    rawIcon = null;
                }
                Log("Error in reading icon from stream, draw default");
                Log(ex.Message);
                return null;
            }
        }

        [CustomRegisterFunction]
        public static void postDoRegister(Type type, RegistrationType registrationType) {
            Console.WriteLine("Registering " + type.FullName);

            try {
                using (RegistryKey key = Registry.ClassesRoot.OpenSubKey(".apk", true)) {
                    if (key != null) {
                        // disable the shadow under thumbnail, make it more looks like an icon
                        key.SetValue("Treatment", 0);
                    }
                }
            } catch (Exception e) {
                Logging.Error("Setting .apk Treatment value failed. " + e.Message);
            }

            #region Clean up older versions registry
            try {
                using (RegistryKey key = Registry.ClassesRoot.OpenSubKey(@"CLSID\" +
                    type.GUID.ToRegistryString() + @"\InprocServer32")) {
                    if (key != null && key.GetSubKeyNames().Count() != 0) {
                        Console.WriteLine("Found old version in registry, cleaning up ...");
                        foreach (var k in key.GetSubKeyNames()) {
                            if (k != type.Assembly.GetName().Version.ToString()) {
                                Registry.ClassesRoot.DeleteSubKeyTree(@"CLSID\" +
                                    type.GUID.ToRegistryString() + @"\InprocServer32\" + k);
                            }
                        }
                    }
                }
            } catch (Exception e) {
                Logging.Error("Cleaning up older version but see exception. "
                     + e.Message);
            }
            #endregion
        }

        protected override void Log(string message) {
            Utility.Log(this, "", message);
        }
    }
}
