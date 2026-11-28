using ApkQuickReader;
using ApkShellext2.Properties;
using Microsoft.Win32;
using SharpShell.Attributes;
using SharpShell.Diagnostics;
using SharpShell.Extensions;
using SharpShell.ServerRegistration;
using SharpShell.SharpContextMenu;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Diagnostics;
using System.Xml;
using Microsoft.VisualBasic;

namespace ApkShellext2 {
    [Guid("dcb629fc-f86f-456f-8e24-98b9b2643a9b")]
    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.None)]
    [COMServerAssociation(AssociationType.ClassOfExtension, ".apk")]
    [COMServerAssociation(AssociationType.ClassOfExtension, ".ipa")]
    [COMServerAssociation(AssociationType.ClassOfExtension, ".appxbundle")]
    [COMServerAssociation(AssociationType.ClassOfExtension, ".appx")]
    public class ApkContextMenu : SharpContextMenu {
        private static readonly HashSet<string> ReservedDeviceNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        private static Bitmap ResizeResource(Bitmap src, int size) {
            using (src) {
                return Utility.ResizeBitmap(src, size);
            }
        }

        private static string StripInvalidFileNameChars(string input) {
            if (string.IsNullOrEmpty(input))
                return "";
            char[] invalidChars = Path.GetInvalidFileNameChars();
            StringBuilder sb = new StringBuilder(input.Length);
            foreach (char c in input) {
                if (c <= 0x1F || Array.IndexOf(invalidChars, c) >= 0)
                    continue;
                sb.Append(c);
            }
            return sb.ToString();
        }

        /// <summary>
        /// Determines whether this instance can a shell context show menu, given the specified selected file list.
        /// </summary>
        /// <returns>
        ///   <c>true</c> if this instance should show a shell context menu for the specified file list; otherwise, <c>false</c>.
        /// </returns>
        protected override bool CanShowMenu() {
            return true;
        }

        /// <summary>
        /// Creates the context menu. This can be a single menu item or a tree of them.
        /// </summary>
        /// <returns>The context menu for the shell context menu.</returns>
        protected override ContextMenuStrip CreateMenu() {
            Utility.Localize();

            var menu = new ContextMenuStrip();

            string newVerAvai = "";
            if (Utility.NewVersionAvailible() && Utility.GetSetting("ShowNewVersion", "True") == "True")
                newVerAvai = " (" + string.Format(Resources.strNewVersionAvailible, Utility.GetSetting("LatestVersion")) + ")";
            var mainMenu = new ToolStripMenuItem {
                Text = Properties.Resources.menuMain + newVerAvai
            };

            int size = mainMenu.Height + 1;

            bool hasapk = false, hasipa = false, hasappx = false, hasappxbundle = false;
            foreach (var p in SelectedItemPaths) {
                if (p.EndsWith(AppPackageReader.extAPK, StringComparison.OrdinalIgnoreCase))
                    hasapk = true;
                if (p.EndsWith(AppPackageReader.extIPA, StringComparison.OrdinalIgnoreCase))
                    hasipa = true;
                if (p.EndsWith(AppPackageReader.extAPPX, StringComparison.OrdinalIgnoreCase))
                    hasappx = true;
                if (p.EndsWith(AppPackageReader.extAPPXBUNDLE, StringComparison.OrdinalIgnoreCase))
                    hasappxbundle = true;
            }

            bool singleSelected = SelectedItemPaths.Count() == 1;
            string appname = "";
            if (singleSelected) {
                try {
                    using (AppPackageReader reader = AppPackageReader.Read(SelectedItemPaths.ElementAt(0)))
                        appname = reader.AppName;
                } catch (Exception ex) {
                    Log("Error reading app name: " + ex.Message);
                }
            }

            #region Rename Menu
            ToolStripMenuItem renameMenu = new ToolStripMenuItem() {
                Image = ResizeResource(Properties.NonLocalizeResources.iconRename, size)
            };

            if (singleSelected) {
                string newName = getNewFileName(SelectedItemPaths.ElementAt(0));
                if (newName != "") {
                    renameMenu.Text = string.Format(Resources.menuRenameAs, Path.GetFileName(newName));
                } else {
                    renameMenu.Text = Resources.strReadFileFailed;
                    renameMenu.Enabled = false;
                }
            } else {
                string renamePattern = Utility.GetSetting("RenamePattern", NonLocalizeResources.strRenamePatternDefault);
                renameMenu.Text = string.Format(Resources.menuRenameAs, renamePattern);
            }

            renameMenu.Click += (sender, args) => renameWithVersion();
            mainMenu.DropDownItems.Add(renameMenu);

            #endregion

            #region Dump menu
            if (hasapk) {
                var dumpMenu = new ToolStripMenuItem {
                    Text = Resources.menuDump,
                    Image = ResizeResource(NonLocalizeResources.output, size),
                };
                var manifestMenu = new ToolStripMenuItem {
                    Text = Resources.menuDumpManifest,
                };
                var dumpotherMenu = new ToolStripMenuItem {
                    Text = Resources.menuDumpOthers,
                };
                dumpMenu.DropDownItems.Add(manifestMenu);
                dumpMenu.DropDownItems.Add(dumpotherMenu);
                manifestMenu.Click += (sender, args) => dumpManifest();
                dumpotherMenu.Click += (sender, args) => dumpXML();
                mainMenu.DropDownItems.Add(dumpMenu);
            }
            #endregion

            mainMenu.DropDownItems.Add("-");

            if (hasapk) {
                #region APK Menu
                ToolStripMenuItem storeMenu = new ToolStripMenuItem {
                    Text = Resources.strSearchStore
                };

                ToolStripMenuItem subMenu = null;
                string apkLabel = singleSelected ? appname : AppPackageReader.extAPK;

                if (Utility.GetSetting("ShowGooglePlay", "True") == "True") {
                    subMenu = new ToolStripMenuItem {
                        Text = string.Format(Resources.menuGotoGooglePlay, apkLabel),
                        Image = ResizeResource(NonLocalizeResources.iconGooglePlay, size)
                    };

                    subMenu.Click += (sender, args) => gotoGooglePlay();
                    storeMenu.DropDownItems.Add(subMenu);
                    subMenu.Enabled = singleSelected || (Utility.GetSetting("ShowAppStoreWhenMultiSelected", "True") == "True");
                }

                if (Utility.GetSetting("ShowAmazonStore", "True") == "True") {
                    subMenu = new ToolStripMenuItem {
                        Text = string.Format(Resources.menuGotoAmazonAppStore, apkLabel),
                        Image = ResizeResource(NonLocalizeResources.iconAmazonStore, size)
                    };

                    subMenu.Click += (sender, args) => gotoAmazonAppStore();
                    storeMenu.DropDownItems.Add(subMenu);
                    subMenu.Enabled = singleSelected || Utility.GetSetting("ShowAppStoreWhenMultiSelected", "True") == "True";
                }

                if (Utility.GetSetting("ShowApkMirror", "False") == "True") {
                    subMenu = new ToolStripMenuItem {
                        Text = string.Format(Resources.menuGotoApkMirror, apkLabel),
                        Image = ResizeResource(NonLocalizeResources.iconApkMirror, size)
                    };
                    subMenu.Click += (sender, args) => gotoApkMirror();
                    storeMenu.DropDownItems.Add(subMenu);
                    subMenu.Enabled = (singleSelected || Utility.GetSetting("ShowAppStoreWhenMultiSelected", "True") == "True");
                }

                if (storeMenu.DropDownItems.Count > 0) {
                    storeMenu.Image = ResizeResource(NonLocalizeResources.iconGooglePlay, size);
                    mainMenu.DropDownItems.Add(storeMenu);
                } else {
                    storeMenu.Dispose();
                }
                #endregion
            }
            if (hasipa && Utility.GetSetting("ShowAppleStore", "True") == "True") {
                #region AppleStore Menu
                string ipaLabel = singleSelected ? appname : AppPackageReader.extIPA;
                var appleMenu = new ToolStripMenuItem {
                    Text = string.Format(Resources.menuGotoAppleAppStore, ipaLabel),
                    Image = ResizeResource(NonLocalizeResources.iconAppStore, size)
                };
                appleMenu.Click += (sender, args) => gotoAppleStore();
                mainMenu.DropDownItems.Add(appleMenu);
                appleMenu.Enabled = singleSelected ||
                    Utility.GetSetting("ShowAppStoreWhenMultiSelected", "True") == "True";
                #endregion
            }

            if ((hasappx || hasappxbundle) && Utility.GetSetting("ShowMSStore", "True") == "True") {
                #region MS Store Menu
                string msLabel = singleSelected ? appname :
                    (AppPackageReader.extAPPX + @"/" + AppPackageReader.extAPPXBUNDLE);
                var msMenu = new ToolStripMenuItem {
                    Text = string.Format(Resources.menuGotoMicrosoftStore, msLabel),
                    Image = ResizeResource(NonLocalizeResources.iconMSStore, size)
                };
                msMenu.Click += (sender, args) => gotoMicrosoftStore();
                mainMenu.DropDownItems.Add(msMenu);
                msMenu.Enabled = singleSelected ||
                    Utility.GetSetting("ShowAppStoreWhenMultiSelected", "True") == "True";
                #endregion
            }

            #region Preferences Menu
            var settingsMenu = new ToolStripMenuItem {
                Text = Resources.menuPreferences,
                Image = ResizeResource(Properties.NonLocalizeResources.logo, size)
            };
            if (mainMenu.DropDownItems.Count > 1) {
                mainMenu.DropDownItems.Add("-");
            }
            settingsMenu.Click += (sender, args) => showSettings();
            mainMenu.DropDownItems.Add(settingsMenu);
            #endregion

            #region Mainmenu Icon
            if (Utility.GetSetting("ShowMenuIcon", "True") == "True") {
                // if choose multiple files, will create a icon with upto 3 icons together
                Bitmap b = null;
                try { // draw multiple icons
                    int totalIconToDraw = (SelectedItemPaths.Count() > 3) ? 3 : SelectedItemPaths.Count();
                    b = new Bitmap(size, size);
                    bool anyDrawn = false;
                    using (Graphics g = Graphics.FromImage(b)) {
                        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                        for (int i = 0; i < totalIconToDraw; i++) {
                            using (AppPackageReader reader = AppPackageReader.Read(SelectedItemPaths.ElementAt(totalIconToDraw - i - 1))) {
                                reader.setFlag("ImageSize", size);
                                using (Bitmap icon = reader.Icon) {
                                    if (icon != null) {
                                        g.DrawImage(icon, i * 3, i * 3, size - 2 * totalIconToDraw, size - 2 * totalIconToDraw);
                                        anyDrawn = true;
                                    }
                                }
                            }
                        }
                    }
                    if (anyDrawn) {
                        mainMenu.Image = b;
                        b = null;
                    } else {
                        b.Dispose();
                        b = null;
                        mainMenu.Image = ResizeResource(Properties.NonLocalizeResources.logo, size);
                    }
                } catch (Exception ex) {
                    if (b != null)
                        b.Dispose();
                    mainMenu.Image = ResizeResource(Properties.NonLocalizeResources.logo, size);
                    Log("Error happens during extracting icon " + ex.Message);
                }
            } else {
                mainMenu.Image = ResizeResource(Properties.NonLocalizeResources.logo, size);
            }
            #endregion

            menu.Items.Add(mainMenu);

            Utility.CheckUpdate();
            return menu;
        }

        /// <summary>
        /// get the new filename for renaming function
        /// </summary>
        /// <returns></returns>
        private string getNewFileName(string path) {
            string suffix = Path.GetExtension(path);
            string newFileName = "";
            string renamePattern = Utility.GetSetting("RenamePattern", NonLocalizeResources.strRenamePatternDefault);

            try {
                using (AppPackageReader reader = AppPackageReader.Read(path)) {
                    newFileName = ReplaceVariables(renamePattern, reader);
                }

                newFileName = StripInvalidFileNameChars(newFileName);
                if (Utility.GetSetting("ReplaceSpace") == "True") {
                    string replaceChar = StripInvalidFileNameChars(Utility.GetSetting("ReplaceSpaceChar", "_"));
                    newFileName = Regex.Replace(newFileName, @"\s+", replaceChar);
                }
                newFileName = newFileName.TrimEnd('.', ' ');
                if (string.IsNullOrEmpty(newFileName))
                    return "";

                int firstDot = newFileName.IndexOf('.');
                string baseSegment = firstDot >= 0 ? newFileName.Substring(0, firstDot) : newFileName;
                if (ReservedDeviceNames.Contains(baseSegment)) {
                    newFileName = "_" + newFileName;
                }

                string oldFileName = Path.GetFileName(path);
                string folderPath = Path.GetDirectoryName(path);
                string tmpFileName = newFileName + suffix;

                int i = 0;
                while (File.Exists(Path.Combine(folderPath, tmpFileName)) &&
                    !string.Equals(tmpFileName, oldFileName, StringComparison.OrdinalIgnoreCase)) {
                    i++;
                    tmpFileName = newFileName + "_(" + i.ToString() + ")" + suffix;
                }
                newFileName = Path.Combine(folderPath, tmpFileName);
            } catch {
                newFileName = "";
            }
            return newFileName;
        }

        private void dumpXML() {
            string xml = Interaction.InputBox(Resources.strDumpXMLPrompt, Resources.strDumpXML);
            if (string.IsNullOrWhiteSpace(xml))
                return;
            foreach (var path in SelectedItemPaths) {
                if (path.EndsWith(AppPackageReader.extAPK, StringComparison.OrdinalIgnoreCase)) {
                    dumpXML(path, xml);
                }
            }
        }

        private void dumpXML(string apk, string xml) {
            if (!apk.EndsWith(AppPackageReader.extAPK, StringComparison.OrdinalIgnoreCase))
                return;
            try {
                using (AppPackageReader baseReader = AppPackageReader.Read(apk)) {
                    ApkReader reader = baseReader as ApkReader;
                    if (reader == null)
                        return;
                    XmlDocument doc = reader.ExtractCompressedXml(xml);
                    if (doc == null)
                        return;
                    string safeXmlName = Regex.Replace(xml, @"[\/:*?""<>|]+", "_");
                    string filepath = apk + "." + safeXmlName;
                    XmlWriterSettings setting = new XmlWriterSettings();
                    setting.Indent = true;
                    using (XmlWriter writer = XmlWriter.Create(filepath, setting)) {
                        doc.WriteTo(writer);
                    }
                }
            } catch (Exception ex) {
                Log(ex.Message + "\nError happens during extracting " + xml + " in " + apk);
            }
        }

        private void dumpManifest() {
            foreach (var path in SelectedItemPaths) {
                if (path.EndsWith(AppPackageReader.extAPK, StringComparison.OrdinalIgnoreCase)) {
                    dumpXML(path, "androidmanifest.xml");
                }
            }
        }

        public static string ReplaceVariables(string ori, AppPackageReader reader) {
            if (string.IsNullOrEmpty(ori))
                return "";
            string[] tokens = ori.Split(new char[] { '%' });
            StringBuilder newstr = new StringBuilder(ori.Length);
            bool inpattern = false;
            foreach (string t in tokens) {
                if (!inpattern) {
                    newstr.Append(t);
                } else {
                    string replacement = "";
                    if (t == NonLocalizeResources.varAppName)
                        replacement = reader.AppName;
                    else if (t == NonLocalizeResources.varAppid)
                        replacement = reader.AppID;
                    else if (t == NonLocalizeResources.varPackage)
                        replacement = reader.PackageName;
                    else if (t == NonLocalizeResources.varPublisher)
                        replacement = reader.Publisher;
                    else if (t == NonLocalizeResources.varVersion)
                        replacement = reader.Version;
                    else if (t == NonLocalizeResources.varRevision)
                        replacement = reader.Revision;
                    else if (t == NonLocalizeResources.varFileSize)
                        replacement = Utility.getFileSize(reader.FileName);
                    else if (t == NonLocalizeResources.varOS)
                        replacement = (reader.Type == AppPackageReader.AppType.AndroidApp ? "Android"
                            : (reader.Type == AppPackageReader.AppType.iOSApp ? "iOS"
                            : "Windows"));
                    else if (t == NonLocalizeResources.varLastModify)
                        replacement = File.GetLastWriteTime(reader.FileName).ToString("dd/MM/yy HH:mm:ss");
                    else if (t == NonLocalizeResources.varDebuggable)
                        replacement = (reader.Type == AppPackageReader.AppType.AndroidApp) ?
                            (((ApkReader)reader).Debuggable ? "Debug" : "Release") : "";
                    else if (reader.Type == AppPackageReader.AppType.AndroidApp) {
                        try {
                            var apkreader = reader as ApkReader;
                            if (apkreader != null) {
                                string regstr = NonLocalizeResources.varAttribute;
                                Regex rx = new Regex(regstr, RegexOptions.None, TimeSpan.FromSeconds(1));
                                Match m = rx.Match(t);
                                if (m.Success) {
                                    string tag = m.Groups[1].Value;
                                    string attr = m.Groups[2].Value;
                                    replacement = apkreader.QuickSearchManifestXml(tag, attr);
                                }
                            }
                        } catch (Exception ex) {
                            Utility.Log(null, "Replace variables", ex.Message + "\nError happens during replacing " + NonLocalizeResources.varAttribute);
                        }
                    }
                    newstr.Append(replacement);
                }
                inpattern = !inpattern;
            }
            if (inpattern) {
                Utility.Log(null, "Replace variable", "% is not in pair.");
            }
            return newstr.ToString();
        }

        private void renameWithVersion() {
            foreach (var path in SelectedItemPaths) {
                try {
                    string newFilename = getNewFileName(path);
                    if (string.IsNullOrEmpty(newFilename) || string.Equals(path, newFilename, StringComparison.OrdinalIgnoreCase))
                        continue;
                    File.Move(path, newFilename);
                } catch (Exception e) {
                    Log("Exception happens during rename: " + e.Message);
                }
            }
        }

        private void OpenStoreUrl(string urlTemplate, string rawParam) {
            if (string.IsNullOrWhiteSpace(rawParam))
                return;
            string url = string.Format(urlTemplate, Uri.EscapeDataString(rawParam.Trim()));
            Uri uri;
            if (Uri.TryCreate(url, UriKind.Absolute, out uri) && uri.Scheme == Uri.UriSchemeHttps) {
                Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            }
        }

        private void gotoGooglePlay() {
            foreach (var p in SelectedItemPaths) {
                if (!p.EndsWith(AppPackageReader.extAPK, StringComparison.OrdinalIgnoreCase))
                    continue;
                try {
                    using (ApkReader reader = new ApkReader(p)) {
                        OpenStoreUrl(Properties.NonLocalizeResources.urlGooglePlay, reader.PackageName);
                    }
                } catch (Exception ex) {
                    Log("Error opening Google Play for " + Path.GetFileName(p) + ": " + ex.Message);
                }
            }
        }

        private void gotoAmazonAppStore() {
            foreach (var p in SelectedItemPaths) {
                if (!p.EndsWith(AppPackageReader.extAPK, StringComparison.OrdinalIgnoreCase))
                    continue;
                try {
                    using (ApkReader reader = new ApkReader(p)) {
                        OpenStoreUrl(Properties.NonLocalizeResources.urlAmazonAppStore, reader.PackageName);
                    }
                } catch (Exception ex) {
                    Log("Error opening Amazon AppStore for " + Path.GetFileName(p) + ": " + ex.Message);
                }
            }
        }

        private void gotoApkMirror() {
            foreach (var p in SelectedItemPaths) {
                if (!p.EndsWith(AppPackageReader.extAPK, StringComparison.OrdinalIgnoreCase))
                    continue;
                try {
                    using (ApkReader reader = new ApkReader(p)) {
                        OpenStoreUrl(Properties.NonLocalizeResources.urlApkMirror, reader.PackageName);
                    }
                } catch (Exception ex) {
                    Log("Error opening ApkMirror for " + Path.GetFileName(p) + ": " + ex.Message);
                }
            }
        }

        private void gotoAppleStore() {
            foreach (var p in SelectedItemPaths) {
                if (!p.EndsWith(AppPackageReader.extIPA, StringComparison.OrdinalIgnoreCase))
                    continue;
                try {
                    using (IpaReader reader = AppPackageReader.Read(p) as IpaReader) {
                        if (reader != null) {
                            OpenStoreUrl(Properties.NonLocalizeResources.urlAppleStore, reader.AppID);
                        }
                    }
                } catch (Exception ex) {
                    Log(Path.GetFileName(p) + " " + ex.Message + Environment.NewLine + "Cannot get appid.");
                }
            }
        }

        private void gotoMicrosoftStore() {
            foreach (var p in SelectedItemPaths) {
                if (!p.EndsWith(AppPackageReader.extAPPX, StringComparison.OrdinalIgnoreCase) &&
                    !p.EndsWith(AppPackageReader.extAPPXBUNDLE, StringComparison.OrdinalIgnoreCase))
                    continue;
                try {
                    using (AppPackageReader reader = AppPackageReader.Read(p)) {
                        string query = !string.IsNullOrWhiteSpace(reader.AppID) ? reader.AppID : reader.PackageName;
                        OpenStoreUrl(Properties.NonLocalizeResources.urlMicrosoftStore, query);
                    }
                } catch (Exception ex) {
                    Log("Error opening Microsoft Store for " + Path.GetFileName(p) + ": " + ex.Message);
                }
            }
        }

        private void showSettings() {
            using (Preferences settingForm = new Preferences()) {
                settingForm.currentFile = SelectedItemPaths.ElementAt(0);
                settingForm.ShowDialog();
            }
        }

        [CustomRegisterFunction]
        public static void postDoRegister(Type type, RegistrationType registrationType) {
            Console.WriteLine("Registering " + type.FullName);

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
            string s = (SelectedItemPaths.Count() >0) ?Path.GetFileName(SelectedItemPaths.ElementAt(0)): "";
            Utility.Log(this, s, message);
        }
    }
}
