using Microsoft.Win32;
using SharpShell.Diagnostics;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading;
using SharpShell.Extensions;
using SharpShell.Interop;
using ApkShellext2.Properties;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace ApkShellext2 {
    public static class Utility {
        private static Mutex checkUpdateMutex = new Mutex(false, @"Local\ApkShellextCheckUpdate");

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        public static Icon BitmapToIcon(Bitmap bitmap) {
            if (bitmap == null)
                return null;
            IntPtr hIcon = bitmap.GetHicon();
            try {
                using (Icon tmp = Icon.FromHandle(hIcon)) {
                    return (Icon)tmp.Clone();
                }
            } finally {
                DestroyIcon(hIcon);
            }
        }

        /// <summary>
        /// resize bitmap with high quality
        /// </summary>
        /// <param name="original"></param>
        /// <param name="width"></param>
        /// <param name="height"></param>
        /// <returns></returns>
        public static Bitmap ResizeBitmap(Bitmap original, Size size) {
            // Get better image while stretch
            if (original != null) {
                Bitmap b = new Bitmap(size.Width, size.Height);
                using (Graphics g = Graphics.FromImage(b))
                using (ImageAttributes wrapMode = new ImageAttributes()) {
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.CompositingQuality = CompositingQuality.HighQuality;
                    g.SmoothingMode = SmoothingMode.HighQuality;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    wrapMode.SetWrapMode(WrapMode.TileFlipXY);

                    g.DrawImage(original,
                        new Rectangle(0, 0, size.Width, size.Height),
                        0, 0, original.Width, original.Height,
                        GraphicsUnit.Pixel,
                        wrapMode);
                }
                return b;
            } else {
                return null;
            }
        }

        /// <summary>
        /// resize a rectangle bitmap
        /// </summary>
        /// <param name="orignial"></param>
        /// <param name="width"></param>
        /// <returns></returns>
        public static Bitmap ResizeBitmap(Bitmap original, int width) {
            return ResizeBitmap(original, new Size(width, width));
        }

        #region set/get registry settings
        public const bool UseRegisteryForSettings = true;

        //public const string keyLanguage = @"language";
        //public const string keyMultiSelectShowStore = @"AlwaysShowGooglePlay";
        //public const string keyShowGooglePlay = @"ShowGooglePlay";
        //public const string keyShowAmazonStore = @"ShowAmazonStore";
        //public const string keyShowApkMirror = @"ShowApkMirror";
        //public const string keyShowAppleStore = @"ShowAppleStore";
        //public const string keyShowMSStore = @"ShowMSStore";
        //public const string keyRenameWithVersionCode = @"RenameWithVersionCode";
        //public const string keyShowOverlay = @"ShowOverLayIcon";
        //public const string keyShowIpaIcon = @"ShowIpaIcon";
        //public const string keyShowAppxIcon = @"ShowAppxIcon";
        //public const string keyShowMenuIcon = @"ShowMenuIcon";
        //public const string keyRenamePattern = @"RenamePattern";
        //public const string keyToolTipPattern = @"ToolTipPattern";
        //public const string keyEnableThumbnail = @"EnableThumbnail";
        //public const string keyStretchThumbnail = @"StretchThumbnail";
        //public const string keyLastCheckUpdateTime = @"LastCheckUpdateTime";

        public static void SetRegistrySetting(string key, int value) {
            try {
                string assembly_name = System.Reflection.Assembly.GetExecutingAssembly().GetName().Name;
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"SOFTWARE\" + assembly_name)) {
                    k.SetValue(key, value);
                }
            } catch (Exception ex) {
                Logging.Log("Error happens during write settings :" + ex.Message);
            }
        }

        public static void setRegistrySettingString(string key, string value) {
            try {
                string assembly_name = Assembly.GetExecutingAssembly().GetName().Name;
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"SOFTWARE\" + assembly_name)) {
                    k.SetValue(key, value);
                }
            } catch (Exception ex) {
                Logging.Log("Error happens during write settings :" + ex.Message);
            }
        }

        static object getRegisterySetting(string key, object defValue) {
            string assembly_name = Assembly.GetExecutingAssembly().GetName().Name;
            try {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\" + assembly_name)) {
                    if (k == null)
                        return defValue;
                    return k.GetValue(key, defValue);
                }
            } catch (Exception ex) {
                Logging.Log("Error happens during reading settings :" + ex.Message);
                return defValue;
            }
        }

        public static int getRegistrySetting(string key, int defValue = 0) {
            return (int)getRegisterySetting(key, defValue);
        }

        public static string getRegistrySettingString(string key, string defValue = "") {
            return (string)getRegisterySetting(key, defValue);
        }

#pragma warning disable CS0162 // Unreachable code detected
        public static string GetSetting(string key, string defvalue = "") {
            if (UseRegisteryForSettings) {
                object val = getRegisterySetting(key, defvalue);
                return val != null ? val.ToString() : defvalue;
            } else {
                object val = Settings.Default[key];
                return val != null ? val.ToString() : defvalue;
            }
        }

        public static void SaveSetting(string key, object value) {
            if (UseRegisteryForSettings) {
                setRegistrySettingString(key, value != null ? value.ToString() : "");
            } else {
                Settings.Default[key] = value;
                Settings.Default.Save();
            }
        }
#pragma warning restore CS0162 // Unreachable code detected
        #endregion

        /// <summary>
        /// Set the resource culture used for localized UI strings without mutating the host thread culture.
        /// </summary>
        public static void Localize() {
            string lang = Utility.GetSetting("Language", "en-US");
            if (Resources.Culture == null || !string.Equals(Resources.Culture.Name, lang, StringComparison.OrdinalIgnoreCase)) {
                try {
                    Resources.Culture = new CultureInfo(lang);
                } catch {
                    Resources.Culture = new CultureInfo("en-US");
                } finally {
                    Log(null, "Localize", "Set Resources culture to " + Resources.Culture.DisplayName);
                }
            }
        }

        /// <summary>
        ///  Enumerate satallite dll folders, get lang code
        /// </summary>
        /// <returns></returns>
        public static CultureInfo[] getSupportedLanguages() {
            List<CultureInfo> result = new List<CultureInfo>();
            result.Add(new CultureInfo("en-US")); //default is en-US
            DirectoryInfo dir = new DirectoryInfo(getInstallPath());
            DirectoryInfo[] sub = dir.GetDirectories("??-??");
            foreach (var d in sub) {
                FileInfo[] f = d.GetFiles("ApkShellext2.resources.dll");
                if (f.Length == 1)
                    result.Add(new CultureInfo(d.Name));
            }
            return result.ToArray();
        }

        public static string getInstallPath() {
            string codebase = new Uri(Assembly.GetExecutingAssembly().EscapedCodeBase).LocalPath;
            return Path.GetDirectoryName(codebase);
        }

        public static void CheckUpdate() {
            bool acquired = false;
            try {
                try {
                    acquired = checkUpdateMutex.WaitOne(0);
                } catch (AbandonedMutexException) {
                    acquired = true;
                }
                if (!acquired)
                    return;

                DateTime t;
                if (!DateTime.TryParse(Utility.GetSetting("LastCheckUpdateTime", ""), CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) {
                    t = DateTime.MinValue;
                }
                if (t < DateTime.Today) {
                    Utility.SaveSetting("LastCheckUpdateTime", DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                    Thread thUpdate = new Thread(new ThreadStart(() => { Utility.getLatestVersion(); })) {
                        IsBackground = true
                    };
                    thUpdate.Start();
                }
            } catch (Exception ex) {
                Log(null, "Update", "Error in CheckUpdate: " + ex.Message);
            } finally {
                if (acquired) {
                    checkUpdateMutex.ReleaseMutex();
                }
            }
        }

        public static void getLatestVersion() {
            try {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                HttpWebRequest request = (HttpWebRequest)WebRequest.Create(Properties.NonLocalizeResources.urlGithubHomeLatest);
                request.Timeout = 10000;
                request.ReadWriteTimeout = 10000;
                using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                using (Stream resStream = response.GetResponseStream()) {
                    if (resStream == null)
                        return;
                    using (StreamReader reader = new StreamReader(resStream, Encoding.UTF8)) {
                        char[] buf = new char[128];
                        int count = reader.Read(buf, 0, buf.Length);
                        string s = new string(buf, 0, count).Trim();
                        Version parsedVersion;
                        if (!string.IsNullOrEmpty(s) && Version.TryParse(s, out parsedVersion)) {
                            Utility.SaveSetting("LatestVersion", s);
                            Log(null, "Update", "Get the latest version :" + s);
                        } else {
                            Log(null, "Update", "Invalid latest version string received.");
                        }
                    }
                }
            } catch (Exception ex) {
                Log(null, "Update", "Error During check update:" + ex.Message);
            }
        }

        public static bool NewVersionAvailible() {
            Version latestVersion;
            if (!Version.TryParse(Utility.GetSetting("LatestVersion"), out latestVersion))
                return false;
            Version currentVersion = Assembly.GetExecutingAssembly().GetName().Version;
            return latestVersion > currentVersion;
        }

        public static Bitmap AppTypeIcon(AppPackageReader.AppType type) {
            switch (type) {
                case AppPackageReader.AppType.AndroidApp:
                    return Properties.NonLocalizeResources.iconAndroid;
                case AppPackageReader.AppType.iOSApp:
                    return Properties.NonLocalizeResources.iconApple;
                case AppPackageReader.AppType.WindowsPhoneApp:
                case AppPackageReader.AppType.WindowsPhoneAppBundle:
                    return Properties.NonLocalizeResources.windows;
                default:
                    return null;
            }
        }

        // Overlay icon
        public static Bitmap CombineBitmap(Bitmap backgroud, Bitmap foreground, Rectangle backgroundPos, Rectangle foregroundPos, Size outputSize) {
            Bitmap b = new Bitmap(outputSize.Width, outputSize.Height);
            using (Graphics g = Graphics.FromImage(b))
            using (ImageAttributes wrapMode = new ImageAttributes()) {
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                wrapMode.SetWrapMode(WrapMode.TileFlipXY);
                if (backgroud != null) {
                    g.DrawImage(backgroud, backgroundPos, 0, 0, backgroud.Width, backgroud.Height, GraphicsUnit.Pixel, wrapMode);
                }
                if (foreground != null) {
                    g.DrawImage(foreground, foregroundPos, 0, 0, foreground.Width, foreground.Height, GraphicsUnit.Pixel, wrapMode);
                }
                return b;
            }
        }

        public static string getFileSize(string path) {
            float filesize = new FileInfo(path).Length;
            if (filesize < 1024 * 1024) {  // < 1M
                return string.Format("{0:0.###}K", filesize / 1024);
            } else {
                return string.Format("{0:0.###}M", filesize / 1024 / 1024);
            }
        }

        //public static string[] getSelectedFiles() {
        //    IntPtr handle = User32.GetForegroundWindow();

        //    List<string> selected = new List<string>();

        //    var shell = new Shell32.Shell();
        //    foreach (SHDocVw.InternetExplorer window in shell.Windows()) {
        //        if (window.HWND == (int)handle) {
        //            Shell32.FolderItems items = ((Shell32.IShellFolderViewDual2)window.Document).SelectedItems();
        //            foreach (Shell32.FolderItem item in items) {
        //                selected.Add(item.Path);
        //            }
        //        }
        //    }
        //}

        public static void refreshShell() {
            SharpShell.Interop.Shell32.SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
        }

        public static void Log(object caller, string title, string message) {
#if DEBUG
            string output="";
            //output = "[" + System.DateTime.Now.ToString() + "]";
            if (caller != null)
                output += "<" + caller.GetType().Name + ">";
            if (title != "")
                output += "|" + title + "|";
            SharpShell.Diagnostics.Logging.Log(output + message);
#endif
        }

        
    }
}
