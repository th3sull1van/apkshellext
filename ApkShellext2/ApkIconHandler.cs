using ApkQuickReader;
using Microsoft.Win32;
using SharpShell.Attributes;
using SharpShell.Diagnostics;
using SharpShell.Extensions;
using SharpShell.ServerRegistration;
using SharpShell.SharpIconHandler;
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using ApkShellext2.Properties;
using System.Threading;
using System.Text.RegularExpressions;

namespace ApkShellext2 {
    /// <summary>
    /// This is the icon handler, not only supporting apk, but also other type of apps.
    /// </summary>
    [Guid("1F869CEE-4FDA-35D9-896F-43975A87D1F6")]
    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.None)]
    [COMServerAssociation(AssociationType.ClassOfExtension, ".apk")]
    [COMServerAssociation(AssociationType.ClassOfExtension, ".ipa")]
    [COMServerAssociation(AssociationType.ClassOfExtension, ".appxbundle")]
    [COMServerAssociation(AssociationType.ClassOfExtension, ".appx")]
    public class ApkIconHandler : SharpIconHandler {
        private Bitmap m_icon = null;
        private string m_iconPath = null;
        private int m_extractedSize = 0;

        protected override Icon GetIcon(bool smallIcon, uint iconSize) {
            int requestedSize = Math.Max(1, (int)iconSize);
            if (m_icon != null && (!string.Equals(m_iconPath, SelectedItemPath, StringComparison.OrdinalIgnoreCase) || m_extractedSize < requestedSize)) {
                m_icon.Dispose();
                m_icon = null;
                m_iconPath = null;
                m_extractedSize = 0;
            }

            if (m_icon == null) {
                int extractSize = Math.Max(requestedSize, 256);
                try {
                    using (AppPackageReader reader = AppPackageReader.Read(SelectedItemPath)) {
                        if (reader.Type == AppPackageReader.AppType.iOSApp && Utility.GetSetting("ShowIpaIcon", "True") != "True") {
                            m_icon = Utility.AppTypeIcon(reader.Type);
                        } else if ((reader.Type == AppPackageReader.AppType.WindowsPhoneApp ||
                            reader.Type == AppPackageReader.AppType.WindowsPhoneAppBundle) &&
                            Utility.GetSetting("ShowAppxIcon", "False") != "True") {
                            m_icon = Utility.AppTypeIcon(reader.Type);
                        } else {
                            m_icon = reader.getIcon(new Size(extractSize, extractSize));
                        }
                        if (m_icon == null)
                            throw new Exception("Cannot find Icon for " + Path.GetFileName(SelectedItemPath) + ", draw default");
                    }
                    if (Utility.GetSetting("ShowOverLayIcon") == "True") {
                        using (Bitmap overlay = Utility.AppTypeIcon(AppPackageReader.getAppType(SelectedItemPath))) {
                            if (overlay != null) {
                                Bitmap combined = Utility.CombineBitmap(m_icon,
                                    overlay,
                                    new Rectangle((int)(m_icon.Width * 0.05), 0, (int)(m_icon.Width * 0.95), (int)(m_icon.Height * 0.95)),
                                    new Rectangle(0, m_icon.Height / 2, m_icon.Width / 2, m_icon.Height / 2),
                                    new Size(m_icon.Width, m_icon.Height));
                                m_icon.Dispose();
                                m_icon = combined;
                            }
                        }
                    }
                    m_iconPath = SelectedItemPath;
                    m_extractedSize = extractSize;
                } catch (Exception ex) {
                    if (m_icon != null) {
                        m_icon.Dispose();
                        m_icon = null;
                    }
                    Log("Error in reading icon for " + Path.GetFileName(SelectedItemPath) + ", draw default : " + ex.Message);
                    // read error, draw the default icon
                    try {
                        m_icon = Utility.AppTypeIcon(AppPackageReader.getAppType(SelectedItemPath));
                        m_iconPath = SelectedItemPath;
                        m_extractedSize = extractSize;
                    } catch {
                        m_icon = null;
                        m_iconPath = null;
                        m_extractedSize = 0;
                    }
                }
            }

            if (m_icon == null)
                return null;

            if (m_icon.Width == requestedSize && m_icon.Height == requestedSize) {
                return Utility.BitmapToIcon(m_icon);
            }

            using (Bitmap resized = Utility.ResizeBitmap(m_icon, new Size(requestedSize, requestedSize))) {
                return Utility.BitmapToIcon(resized);
            }
        }

        [CustomRegisterFunction]
        public static void postDoRegister(Type type, RegistrationType registrationType) {
            Console.WriteLine("Registering " + type.FullName + " Version " + type.Assembly.GetName().Version.ToString());

            // Todo: clean other icon handler as they were integrated
            //"d5ff6172-1ae5-4c4a-a207-5a2dd100891e"
            //"a0ac4758-12d3-4dcf-9d12-03faaa3c0a9d"

            #region Clean up apkshellext registry
            try {
                string oldVersionClassName = @"KKHomeProj.ApkShellExt.ApkShellExt";
                string oldVersionCLID = "";
                using (RegistryKey key = Registry.ClassesRoot.OpenSubKey(oldVersionClassName + @"\CLSID")) {
                    if (key != null) {
                        Console.WriteLine("Found old version in registry, cleaning up ...");
                        oldVersionCLID = (string)key.GetValue(null);
                        key.Close();
                        Registry.ClassesRoot.DeleteSubKeyTree(oldVersionClassName);
                    }
                }
                if (!string.IsNullOrEmpty(oldVersionCLID)) {
                    using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Classes\CLSID\" + oldVersionCLID)) {
                        if (key != null) {
                            key.Close();
                            Registry.LocalMachine.DeleteSubKeyTree(@"SOFTWARE\Classes\CLSID\" + oldVersionCLID);
                        }
                    }
                    using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Approved", true)) {
                        if (key != null) {
                            key.DeleteValue(oldVersionCLID, false);
                        }
                    }
                }
            } catch (Exception e) {
                Logging.Error("Cleaning up apkshellext remaining registry items but see exception" +
                    e.Message);
            }
            #endregion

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

            #region restore the old settings from registry
            // This is not possible as at this time, the user is admin, which is different when running explorer, so comment this out for now.
            //Settings.Default.ShowAppStoreWhenMultiSelected = Utility.getRegistrySetting(Utility.keyMultiSelectShowStore) == 1;
            //Settings.Default.ShowGooglePlay = Utility.getRegistrySetting(Utility.keyShowGooglePlay) == 1;
            //Settings.Default.ShowOverLayIcon = Utility.getRegistrySetting(Utility.keyShowOverlay) == 1;
            //Settings.Default.ShowIpaIcon = Utility.getRegistrySetting(Utility.keyShowIpaIcon) == 1;
            //Settings.Default.ShowAppxIcon = Utility.getRegistrySetting(Utility.keyShowAppxIcon) == 1;
            //Settings.Default.ShowMenuIcon = Utility.getRegistrySetting(Utility.keyShowMenuIcon) == 1;

            //if (Utility.getRegistrySetting(Utility.keyRenameWithVersionCode) == 1) {
            //    Settings.Default.RenamePattern = Resources.strRenamePatternDefault + "_" + Resources.varRevision;
            //}

            //int lang = Utility.getRegistrySetting(Utility.keyLanguage, -1);
            //if (lang != -1) {
            //    Settings.Default.Language = lang;
            //}
            //Settings.Default.Save();
            #endregion

            #region Enable debug log
#if DEBUG
            using (RegistryKey softwareKey = Registry.LocalMachine.OpenSubKey(@"SOFTWARE", true)) {
                if (softwareKey != null) {
                    using (RegistryKey key = softwareKey.CreateSubKey(@"SharpShell", RegistryKeyPermissionCheck.ReadWriteSubTree)) {
                        if (key != null) {
                            key.SetValue("LoggingMode", 4);
                            key.SetValue("LogPath", @"%AppData%\apkshellext.log", RegistryValueKind.ExpandString);
                        }
                    }
                }
            }
#endif
            #endregion
        }

        protected override void Log(string message) {
            Utility.Log(this, Path.GetFileName(SelectedItemPath), message);
        }
    }
}
