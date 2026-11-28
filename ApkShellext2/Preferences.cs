using SharpShell.Diagnostics;
using System;
using System.Drawing;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using ApkShellext2.Properties;
using System.Globalization;
using System.Configuration;
using System.Diagnostics;

namespace ApkShellext2 {

    public partial class Preferences : Form {
        public Preferences() {
            InitializeComponent();
        }

        public string currentFile = "";
        private bool formLoaded = false;
        private bool needClearThumbnailCache = false;
        private Icon _customIcon = null;

        private static readonly string[] AdaptiveIconMaskKeys = new string[] {
            "Squircle",
            "RoundedSquare",
            "Circle",
            "Teardrop",
            "Square",
            "None"
        };

        private static readonly string[] AdaptiveIconMaskLabels = new string[] {
            "Squircle (Default)",
            "Rounded Square",
            "Circle",
            "Teardrop",
            "Square",
            "None (Full)"
        };

        private void Preferences_Load(object sender, EventArgs e) {
            formLoaded = false;
            Utility.Localize();

            Log("Using setting file from: " + ConfigurationManager.OpenExeConfiguration(ConfigurationUserLevel.PerUserRoamingAndLocal).FilePath);

            #region Initialize text
            this.Text = Resources.strPreferencesCaption;
            Icon newIcon;
            using (Bitmap src = Properties.NonLocalizeResources.logo)
            using (Bitmap resized = Utility.ResizeBitmap(src, 16)) {
                newIcon = Utility.BitmapToIcon(resized);
            }
            this.Icon = newIcon;
            if (_customIcon != null)
                _customIcon.Dispose();
            _customIcon = newIcon;

            btnOK.Text = Resources.btnOK;

            // Tree view on the left
            twLeft.BeginUpdate();
            twLeft.Nodes.Clear();
            twLeft.Nodes.Add(new TreeNode(Resources.twGeneral));
            twLeft.Nodes.Add(new TreeNode(Resources.twIcon));
            twLeft.Nodes.Add(new TreeNode(Resources.twContextMenu));
            twLeft.Nodes.Add(new TreeNode(Resources.twRename));
            twLeft.Nodes.Add(new TreeNode(Resources.twInfotip));
            //twLeft.SelectedNode = twLeft.Nodes[Int16.Parse(Utility.GetSetting("LastPanel","0"))];
            twLeft.ExpandAll();
            twLeft.EndUpdate();

            #region General Panel
            // Dropdown
            if (combLanguage.Items.Count == 0) {
                CultureInfo[] culs = Utility.getSupportedLanguages();
                CultureInfo currentCulture = Resources.Culture ?? CultureInfo.CurrentUICulture;
                foreach (var l in culs) {
                    combLanguage.Items.Add(l.NativeName);
                    if (l.LCID == currentCulture.LCID) {
                        combLanguage.Text = l.NativeName;
                    }
                }
                if (combLanguage.Text == "" && culs.Length > 0)
                    combLanguage.Text = culs[0].NativeName;
            }

            lblLanguage.Text = Resources.strLanguages;
            //lblHelpTranslate.Text;
            lblCurrentVersion.Text = string.Format(Resources.strCurrVersion, Assembly.GetExecutingAssembly().GetName().Version.ToString());
            Image oldUpdateImage = btnUpdate.Image;
            if (Utility.NewVersionAvailible()) {
                lblNewVer.Text = string.Format(Resources.strNewVersionAvailible, Utility.GetSetting("LatestVersion"));
                btnUpdate.Text = Resources.btnUpdate;
                using (Bitmap src = Properties.NonLocalizeResources.iconUpdate) {
                    btnUpdate.Image = Utility.ResizeBitmap(src, 16);
                }
                toolTip1.SetToolTip(btnUpdate, Resources.btnUpdateToolTip);
            } else {
                lblNewVer.Text = Resources.strGotLatest;
                btnUpdate.Text = Resources.btnGitHub;
                using (Bitmap src = Properties.NonLocalizeResources.iconGitHub) {
                    btnUpdate.Image = Utility.ResizeBitmap(src, 16);
                }
                toolTip1.SetToolTip(btnUpdate, Resources.strGotoProjectSite);
            }
            if (oldUpdateImage != null)
                oldUpdateImage.Dispose();

            lblHelpTranslate.Text = Resources.strHelpTranslate;

            Image oldPatreonImage = btnPatreon.Image;
            btnPatreon.Text = Resources.strPatreonBtn;
            using (Bitmap src = NonLocalizeResources.Patreon) {
                btnPatreon.Image = Utility.ResizeBitmap(src, 16);
            }
            if (oldPatreonImage != null)
                oldPatreonImage.Dispose();
            toolTip1.SetToolTip(btnPatreon, Resources.strPatreonTip);

            #endregion

            #region Icon Panel
            ckShowOverlay.Text = Resources.strShowOverlayIcon;
            toolTip1.SetToolTip(ckShowOverlay, Resources.strShowOverlayIconToolTip);
            ckShowOverlay.Checked = Utility.GetSetting("ShowOverLayIcon", "False") == "True";
            ckShowIPA.Text = Resources.strShowIpaIcon;
            ckShowIPA.Checked = Utility.GetSetting("ShowIpaIcon", "True") == "True";
            ckShowAppxIcon.Text = Resources.strShowAppxIcon;
            ckShowAppxIcon.Checked = Utility.GetSetting("ShowAppxIcon", "False") == "True";
            ckStretchThumbnail.Text = Resources.strStretchThumbnail;
            ckStretchThumbnail.Checked = Utility.GetSetting("StretchThumbnail", "True") == "True";
            ckEnableThumbnail.Text = Resources.strEnableThumbnail;
            ckEnableThumbnail.Checked = Utility.GetSetting("EnableThumbnail", "True") == "True";
            ckAdaptiveIconSupport.Text = Resources.strSupportAdaptiveIcon;
            ckAdaptiveIconSupport.Checked = Utility.GetSetting("SupportAdaptiveIcon", "False") == "True";

            lblAdaptiveIconMask.Text = Resources.strAdaptiveIconMask;
            if (combAdaptiveIconMask.Items.Count == 0) {
                foreach (string label in AdaptiveIconMaskLabels) {
                    combAdaptiveIconMask.Items.Add(label);
                }
            }
            string savedMask = Utility.GetSetting("AdaptiveIconMask", "Squircle");
            int selectedMaskIndex = 0;
            for (int i = 0; i < AdaptiveIconMaskKeys.Length; i++) {
                if (string.Equals(AdaptiveIconMaskKeys[i], savedMask, StringComparison.OrdinalIgnoreCase)) {
                    selectedMaskIndex = i;
                    break;
                }
            }
            combAdaptiveIconMask.SelectedIndex = selectedMaskIndex;

            btnClearCache.Text = Resources.strClearCache;
            #endregion

            #region ContextMenu Panel
            ckAlwaysShowStore.Text = Resources.strAlwaysShowGooglePlay;
            toolTip1.SetToolTip(ckAlwaysShowStore, Resources.strAlwaysShowGooglePlayToolTip);
            ckAlwaysShowStore.Checked = Utility.GetSetting("ShowAppStoreWhenMultiSelected", "True") == "True";
            ckShowMenuIcon.Checked = Utility.GetSetting("ShowMenuIcon", "True") == "True";
            ckShowMenuIcon.Text = Resources.strShowContextMenuIcon;
            ckShowNewVersionInfo.Checked = Utility.GetSetting("ShowNewVersion", "True") == "True";
            ckShowNewVersionInfo.Text = Resources.strShowNewVerInfo;
            ckShowGoogle.Checked = Utility.GetSetting("ShowGooglePlay", "True") == "True";
            ckShowGoogle.Text = Resources.strShowGooglePlay;
            ckShowAM.Checked = Utility.GetSetting("ShowApkMirror", "False") == "True";
            ckShowAM.Text = Resources.strShowApkMirror;
            ckShowAmazon.Checked = Utility.GetSetting("ShowAmazonStore", "True") == "True";
            ckShowAmazon.Text = Resources.strShowAmazonStore;
            ckShowApple.Checked = Utility.GetSetting("ShowAppleStore", "True") == "True";
            ckShowApple.Text = Resources.strShowAppleStore;
            ckShowMS.Checked = Utility.GetSetting("ShowMSStore", "True") == "True";
            ckShowMS.Text = Resources.strShowMSStore;
            #endregion

            #region Renaming Panel
            lblRenamePattern.Text = Resources.strRenamePattern;
            llbPatternVariables.Text = Resources.strReferToWiki;
            txtRenamePattern.Text = Utility.GetSetting("RenamePattern", NonLocalizeResources.strRenamePatternDefault);

            btnResetRenamePattern.Text = Resources.btnResetPattern;

            ckReplaceSpace.Text = Resources.strReplaceSpaceWith_;
            ckReplaceSpace.Checked = Utility.GetSetting("ReplaceSpace", "False") == "True";
            txtReplaceWhiteSpace.Enabled = ckReplaceSpace.Checked;
            txtReplaceWhiteSpace.Text = Utility.GetSetting("ReplaceSpaceChar", "_");
            #endregion

            #region ToolTip Panel
            lblInfoTipPattern.Text = Resources.strInfoTipPattern;
            txtToolTipPattern.Text = Utility.GetSetting("ToolTipPattern", NonLocalizeResources.strInfoTipDefault);

            btnResetInfoTipPattern.Text = Resources.btnResetPattern;

            llbInfoTipPattVar.Text = Resources.strReferToWiki;
            #endregion

            #endregion

            twLeft.Select();
            pnlRight.Visible = true;
            btnOK.Focus();
            formLoaded = true;
        }

        private void DisablePenels() {
            pnlContextMenu.Visible = false;
            pnlGeneral.Visible = false;
            pnlIcon.Visible = false;
            pnlRenaming.Visible = false;
            pnlInfoTip.Visible = false;
            btnResetInfoTipPattern.Visible = false;
            btnResetRenamePattern.Visible = false;
            btnUpdate.Visible = false;
        }

        private void combLanguage_SelectedIndexChanged(object sender, EventArgs e) {
            if (!formLoaded) return;
            CultureInfo[] culs = Utility.getSupportedLanguages();
            if (combLanguage.SelectedIndex < 0 || combLanguage.SelectedIndex >= culs.Length)
                return;
            CultureInfo cul = culs[combLanguage.SelectedIndex];
            Utility.SaveSetting("Language", cul.Name);
            this.OnLoad(e);
        }

        private void ckShowIPA_CheckedChanged(object sender, EventArgs e) {
            if (!formLoaded) return;
            Utility.SaveSetting("ShowIpaIcon", ckShowIPA.Checked);
            Utility.refreshShell();
        }

        private void ckShowAppxIcon_CheckedChanged(object sender, EventArgs e) {
            if (!formLoaded) return;
            Utility.SaveSetting("ShowAppxIcon", ckShowAppxIcon.Checked);
            Utility.refreshShell();
        }

        private void ckShowOverlay_CheckedChanged(object sender, EventArgs e) {
            if (!formLoaded) return;
            Utility.SaveSetting("ShowOverLayIcon", ckShowOverlay.Checked);
            Utility.refreshShell();
            if (Utility.GetSetting("EnableThumbnail") == "True")
                needClearThumbnailCache = true;
        }

        private void ckShowMenuIcon_CheckedChanged(object sender, EventArgs e) {
            if (!formLoaded) return;
            Utility.SaveSetting("ShowMenuIcon", ckShowMenuIcon.Checked);
        }

        private void ckShowPlay_CheckedChanged(object sender, EventArgs e) {
            if (!formLoaded) return;
            Utility.SaveSetting("ShowAppStoreWhenMultiSelected", ckAlwaysShowStore.Checked);
        }

        private void twLeft_AfterSelect(object sender, TreeViewEventArgs e) {
            DisablePenels();
            if (twLeft.SelectedNode.Text == Resources.twGeneral) {
                pnlGeneral.Visible = true;
                btnUpdate.Visible = true;
            } else if (twLeft.SelectedNode.Text == Resources.twIcon) {
                pnlIcon.Visible = true;
            } else if (twLeft.SelectedNode.Text == Resources.twRename) {
                pnlRenaming.Visible = true;
                btnResetRenamePattern.Visible = true;
            } else if (twLeft.SelectedNode.Text == Resources.twContextMenu) {
                pnlContextMenu.Visible = true;
            } else if (twLeft.SelectedNode.Text == Resources.twInfotip) {
                pnlInfoTip.Visible = true;
                btnResetInfoTipPattern.Visible = true;
            }
            if (formLoaded)
                Utility.SaveSetting("LastPanel", twLeft.SelectedNode.Index);
        }

        private void btnOK_Click(object sender, EventArgs e) {
            if (RenamePatternIsDirty)
                Utility.SaveSetting("RenamePattern", txtRenamePattern.Text);
            if (ToolTipPatternIsDirty)
                Utility.SaveSetting("ToolTipPattern", txtToolTipPattern.Text);
            if (txtReplaceWhiteSpaceDirty)
                Utility.SaveSetting("ReplaceSpaceChar", txtReplaceWhiteSpace.Text);
            this.Close();
        }

        private void ckShowAmazon_CheckedChanged(object sender, EventArgs e) {
            if (!formLoaded) return;
            Utility.SaveSetting("ShowAmazonStore", ckShowAmazon.Checked);
        }

        private void ckbShowGoogle_CheckedChanged(object sender, EventArgs e) {
            if (!formLoaded) return;
            Utility.SaveSetting("ShowGooglePlay", ckShowGoogle.Checked);
        }

        private void btnResetTooltipPattern_Click(object sender, EventArgs e) {
            txtToolTipPattern.Text = NonLocalizeResources.strInfoTipDefault;
        }

        private void btnResetRenamePattern_Click(object sender, EventArgs e) {
            txtRenamePattern.Text = NonLocalizeResources.strRenamePatternDefault;
        }

        private void ckShowApple_CheckedChanged(object sender, EventArgs e) {
            if (!formLoaded) return;
            Utility.SaveSetting("ShowAppleStore", ckShowApple.Checked);
        }

        private void ckShowMS_CheckedChanged(object sender, EventArgs e) {
            if (!formLoaded) return;
            Utility.SaveSetting("ShowMSStore", ckShowMS.Checked);
        }

        private void ckShowAM_CheckedChanged(object sender, EventArgs e) {
            if (!formLoaded) return;
            Utility.SaveSetting("ShowApkMirror", ckShowAM.Checked);
        }

        private bool RenamePatternIsDirty = false;
        private void txtRename_TextChanged(object sender, EventArgs e) {
            RenamePatternIsDirty = formLoaded;
        }

        private bool ToolTipPatternIsDirty = false;
        private void txtToolTipPattern_TextChanged(object sender, EventArgs e) {
            ToolTipPatternIsDirty = formLoaded;
        }

        private void Preferences_FormClosed(object sender, FormClosedEventArgs e) {
            if (_customIcon != null) {
                this.Icon = null;
                _customIcon.Dispose();
                _customIcon = null;
            }
            if (btnUpdate.Image != null) {
                Image img = btnUpdate.Image;
                btnUpdate.Image = null;
                img.Dispose();
            }
            if (btnPatreon.Image != null) {
                Image img = btnPatreon.Image;
                btnPatreon.Image = null;
                img.Dispose();
            }
            if (needClearThumbnailCache) {
                if (System.Windows.Forms.MessageBox.Show(
                    Resources.dialogNeedClearCache,
                    Resources.strClearCache,
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Exclamation) == DialogResult.Yes) {
                    btnClearCache_Click(sender, new EventArgs());
                }
            }
        }

        private void ckReplaceSpace_CheckedChanged(object sender, EventArgs e) {
            if (!formLoaded) return;
            Utility.SaveSetting("ReplaceSpace", ckReplaceSpace.Checked);
            txtReplaceWhiteSpace.Enabled = ckReplaceSpace.Checked;
        }

        private void llbPatternVariables_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e) {
            System.Diagnostics.Process.Start(NonLocalizeResources.urlPatternVarWiki);
        }

        private void btnUpdate_Click_1(object sender, EventArgs e) {
            System.Diagnostics.Process.Start(string.Format(Properties.NonLocalizeResources.urlGithubHomeWithVersion, Assembly.GetExecutingAssembly().GetName().Version.ToString()));
        }

        private void llbInfoTipPattVar_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e) {
            System.Diagnostics.Process.Start(NonLocalizeResources.urlPatternVarWiki);
        }

        private void ckStretchIcon_CheckedChanged(object sender, EventArgs e) {
            if (!formLoaded) return;
            Utility.SaveSetting("StretchThumbnail", ckStretchThumbnail.Checked);
            needClearThumbnailCache = true;
        }

        private void lblHelpTranslate_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e) {
            System.Diagnostics.Process.Start(NonLocalizeResources.urlTranslate);
        }

        private void ckEnableThumbnail_CheckedChanged(object sender, EventArgs e) {
            if (!formLoaded) return;
            Utility.SaveSetting("EnableThumbnail", ckEnableThumbnail.Checked);
            needClearThumbnailCache = true;
        }

        private void Log(string message) {
            Utility.Log(this, "", message);
        }

        private void btnClearCache_Click(object sender, EventArgs e) {
            if (System.Windows.Forms.MessageBox.Show(
                    Resources.dialogClearCache,
                    Resources.strClearCache,
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Exclamation) == DialogResult.Yes) {
                ProcessStartInfo startInfo = new ProcessStartInfo {
                    FileName = "cmd.exe",
                    Arguments = "/c " + NonLocalizeResources.cmdClearCache,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using (Process.Start(startInfo)) { }
            }
        }

        private void CkShowNewVersionInfo_CheckedChanged(object sender, EventArgs e) {
            if (!formLoaded) return;
            Utility.SaveSetting("ShowNewVersion", ckShowNewVersionInfo.Checked);
        }

        private void CkAdaptiveIconSupport_CheckedChanged(object sender, EventArgs e) {
            if (!formLoaded) return;
            Utility.SaveSetting("SupportAdaptiveIcon", ckAdaptiveIconSupport.Checked);
            needClearThumbnailCache = true;
        }

        private void combAdaptiveIconMask_SelectedIndexChanged(object sender, EventArgs e) {
            if (!formLoaded) return;
            if (combAdaptiveIconMask.SelectedIndex < 0 || combAdaptiveIconMask.SelectedIndex >= AdaptiveIconMaskKeys.Length)
                return;
            Utility.SaveSetting("AdaptiveIconMask", AdaptiveIconMaskKeys[combAdaptiveIconMask.SelectedIndex]);
            Utility.refreshShell();
            needClearThumbnailCache = true;
        }

        private void Label1_Click(object sender, EventArgs e) {

        }

        private bool txtReplaceWhiteSpaceDirty = false;
        private void TxtReplaceWhiteSpace_TextChanged(object sender, EventArgs e) {
            txtReplaceWhiteSpaceDirty = formLoaded;
        }

        private void BtnPatreon_Click(object sender, EventArgs e) {
            System.Diagnostics.Process.Start(Properties.NonLocalizeResources.urlPatreon);
        }

        private void Preferences_ResizeBegin(object sender, EventArgs e) {
            
        }
    }
}
