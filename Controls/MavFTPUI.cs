using Ionic.Zip;
using log4net;
using MissionPlanner.ArduPilot;
using MissionPlanner.ArduPilot.Mavlink;
using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    public partial class MavFTPUI : UserControl
    {
        private static readonly ILog log =
            LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        private MAVLinkInterface _mav;
        private MAVFtp _mavftp;
        private readonly FileBrowser _files;
        // the folder being listed is given up for another
        private CancellationTokenSource _listing;

        public MavFTPUI() : this(MainV2.comPort)
        {
        }

        public MavFTPUI(MAVLinkInterface mav)
        {
            _mav = mav;
            _mavftp = new MAVFtp(_mav, _mav.sysidcurrent, (byte)mav.compidcurrent);
            DateTime nextupdate = DateTime.UtcNow;
            _mavftp.Progress += (message, percent) =>
            {
                try
                {
                    if (this.IsDisposed)
                    {
                        _mavftp = null;
                        return;
                    }

                    if (nextupdate < DateTime.UtcNow)
                        this.BeginInvokeIfRequired(() =>
                        {
                            try
                            {
                                nextupdate = DateTime.UtcNow.AddMilliseconds(100);
                                _files.ShowProgress(message, percent);
                            }
                            catch (Exception ex)
                            {
                                log.Error(ex);
                            }
                        });
                }
                catch (Exception ex)
                {
                    log.Error(ex);
                }
            };
            InitializeComponent();

            _files = new FileBrowser(this, splitContainer1, treeView1, listView1, toolStripStatusLabel1, "Vehicle",
                async node => await ListFolder(node).ConfigureAwait(true));
            _files.Add(downloadBurstToolStripMenuItem, Needs.Files, new MyButton(), "Put the files picked on this computer");
            _files.Add(downloadToolStripMenuItem, Needs.Files, tip: "Slower: for a link that the other download fails on");
            _files.Add(uploadToolStripMenuItem, Needs.Nothing, new SecondaryButton(),
                "Put files from this computer in this folder. They can be dropped on the list too.");
            _files.Add(newFolderToolStripMenuItem, Needs.Nothing, new SecondaryButton(), "Make a folder in this one");
            _files.Add(renameToolStripMenuItem, Needs.One, new SecondaryButton(), "Give the file or folder picked another name", Keys.F2);
            _files.Add(deleteToolStripMenuItem, Needs.Anything, new SecondaryButton {Danger = true},
                "Delete what is picked from the vehicle. This can't be undone.", Keys.Delete);
            _files.Add(getCRC32ToolStripMenuItem, Needs.OneFile, tip: "Have the vehicle work out the file's checksum, to compare with a copy's");
            _files.Add(btnMountFuse, "Have the vehicle's files as a drive of this computer, which needs the Dokan driver");
            ShowMounted();
            Disposed += (s, e) => _listing?.Cancel();

            ThemeManager.ApplyThemeTo(this);

            treeView1.PathSeparator = "/";
        }

        private async void PopulateTreeView()
        {
            treeView1.Nodes.Clear();

            TreeNode rootNode = new TreeNode("") { Tag = new DirectoryInfo(@"/", _mavftp) };
            treeView1.Nodes.Add(rootNode);
            await ListFolder(rootNode).ConfigureAwait(true);
            if (!IsDisposed)
                rootNode.Expand();
        }

        // what is in a folder, in place of the one being listed if there is one
        private async Task ListFolder(TreeNode node)
        {
            _listing?.Cancel();
            var cancel = _listing = new CancellationTokenSource();
            _files.StartListing(node);

            DirectoryInfo nodeDirInfo = (DirectoryInfo)node.Tag;
            var dirs = await nodeDirInfo.GetDirectories(cancel).ConfigureAwait(true);
            var files = await nodeDirInfo.GetFiles().ConfigureAwait(true);
            if (cancel.IsCancellationRequested || IsDisposed)
                return;

            var failure = nodeDirInfo.Failure == null ? null
                : _mav.BaseStream?.IsOpen == true ? "The vehicle didn't list this folder: " + nodeDirInfo.Failure
                : "Connect to the vehicle to see its files.";
            _files.EndListing(dirs.Select(a => (a.Name, (object)a)),
                dirs.Select(a => new FileRow(a.Name, true, null, a.ModifiedUtc, nodeDirInfo))
                    .Concat(files.Select(a => new FileRow(a.Name, false, a.Size, a.ModifiedUtc, nodeDirInfo))), failure);

            // ArduPilot 4.6+ already lists @SYS in the root directory, so only add it for older firmware
            if (failure == null && treeView1.Nodes.Count == 1 && node == treeView1.Nodes[0] && dirs.All(a => a.Name != "@SYS"))
                treeView1.Nodes.Add(new TreeNode("@SYS") { Tag = new DirectoryInfo(@"@SYS/", _mavftp) });
        }

        [Serializable]
        public class DirectoryInfo : FileSystemInfo
        {
            private readonly MAVFtp _mavftp;
            private List<MAVFtp.FtpFileInfo> cache;

            public DirectoryInfo(string dir, MAVFtp mavftp, DateTime? modifiedutc = null)
            {
                _mavftp = mavftp;
                FullPath = dir;
                ModifiedUtc = modifiedutc;
            }

            /// <summary>Last modification time, or null if the vehicle did not report one.</summary>
            public DateTime? ModifiedUtc { get; }

            /// <summary>Why it couldn't be listed the last time it was asked for, or null.</summary>
            public string Failure { get; private set; }

            public override string Name
            {
                get { return Path.GetFileName(FullPath); }
            }

            public override bool Exists {
                get { return true; }
            }

            public override void Delete()
            {
                _mavftp.kCmdRemoveDirectory(FullPath, new CancellationTokenSource());
            }

            public async Task<DirectoryInfo[]> GetDirectories(CancellationTokenSource cancel = null)
            {
                try
                {
                    Failure = null;
                    // rerequest every time
                    await Task.Run(() =>
                    {
                        lock (_mavftp)
                        {
                            var clock = Stopwatch.StartNew();
                            cache = _mavftp.kCmdListDirectory(FullPath, cancel ?? new CancellationTokenSource());
                            // an empty folder is told at once; with no answer to any of its tries, nothing comes either
                            if (cache.Count == 0 && clock.ElapsedMilliseconds >= 5000)
                                Failure = "it didn't answer";
                        }
                    }).ConfigureAwait(true);
                    // a nameless entry is the placeholder for one the vehicle skipped
                    return cache.Where(a => a.isDirectory && a.Name != "." && a.Name != ".." && a.Name != "")
                        .Select(a => new DirectoryInfo(a.FullName, _mavftp, a.ModifiedUtc)).ToArray();

                }
                catch (Exception e)
                {
                    log.Error(e);
                    Failure = e.Message;
                    cache = new List<MAVFtp.FtpFileInfo>();
                }

                return new DirectoryInfo[] { };
            }

            public async Task<IEnumerable<MAVFtp.FtpFileInfo>> GetFiles()
            {
                try
                {
                    if (cache == null)
                        await GetDirectories().ConfigureAwait(true);

                    // rerequest every time
                    return cache.Where(a => !a.isDirectory);
                }
                catch (Exception e)
                {
                    log.Error(e);
                }

                return new List<MAVFtp.FtpFileInfo>();
            }
        }

        // does something with the vehicle's files, under a window of how it goes. Whether it wasn't given up by its X; what
        // goes wrong is told by the window
        private bool Work(string what, Action<CancellationTokenSource, IProgressReporterDialogue> work)
        {
            toolStripStatusLabel1.Text = what;
            var cancel = new CancellationTokenSource();
            using (var prd = new PlainWorkDialog(what))
            {
                Action<string, int> progress = (message, percent) => prd.UpdateProgressAndStatus(percent, message);
                _mavftp.Progress += progress;
                prd.doWorkArgs.CancelRequestChanged += (o, args) => cancel.Cancel();
                prd.DoWork += iprd =>
                {
                    try
                    {
                        work(cancel, iprd);
                    }
                    finally
                    {
                        if (cancel.IsCancellationRequested)
                        {
                            iprd.doWorkArgs.CancelAcknowledged = true;
                            _mavftp.kCmdResetSessions();
                        }
                    }
                };
                prd.RunBackgroundOperationAsync();
                _mavftp.Progress -= progress;
            }

            toolStripStatusLabel1.Text = "Ready";
            return !cancel.IsCancellationRequested;
        }

        private void RefreshFolder()
        {
            _files.Open(treeView1.SelectedNode);
        }

        private void ListView1_DragDrop(object sender, DragEventArgs e)
        {
            // later, as what they are dragged from waits for this to return
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            this.BeginInvokeIfRequired(() => UploadFiles(files));
        }

        private void DownloadToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Download(false);
        }

        private void DownloadBurstToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Download(true);
        }

        private void Download(bool burst)
        {
            var sfd = new FolderBrowserDialog();
            sfd.SelectedPath = Settings.GetUserDataDirectory();
            if (sfd.ShowDialog() != DialogResult.OK)
                return;

            foreach (var listView1SelectedItem in listView1.SelectedItems.Cast<ListViewItem>().Where(a => !FileBrowser.IsFolder(a)).ToList())
            {
                if (!DownloadFile(listView1SelectedItem.Text, sfd.SelectedPath, burst))
                    break;
            }
        }

        private bool DownloadFile(string name, string folder, bool burst)
        {
            var path = treeView1.SelectedNode.FullPath + "/" + name;
            return Work("Downloading " + name, (cancel, prd) =>
            {
                var ms = _mavftp.GetFile(path, cancel, burst);
                if (cancel.IsCancellationRequested)
                    return;
                if (ms == null)
                    throw new IOException("The vehicle couldn't open " + name);

                // The vehicle chooses this name, and Path.Combine() honours a rooted
                // or ".."-laden second argument. Reduce it the same way the upload
                // path below already does.
                var safeName = Path.GetFileName(name);
                if (string.IsNullOrEmpty(safeName) || safeName == "." || safeName == "..")
                {
                    log.Error("MAVFTP: refusing unsafe file name: " + name);
                    return;
                }

                // one that is there already stays
                var file = Path.Combine(folder, safeName);
                for (int a = 2; File.Exists(file); a++)
                    file = Path.Combine(folder,
                        Path.GetFileNameWithoutExtension(safeName) + " (" + a + ")" + Path.GetExtension(safeName));
                File.WriteAllBytes(file, ms.ToArray());
            });
        }

        private void UploadToolStripMenuItem_Click(object sender, EventArgs e)
        {
            OpenFileDialog ofd = new OpenFileDialog();
            ofd.Multiselect = true;
            if (ofd.ShowDialog() == DialogResult.OK)
                UploadFiles(ofd.FileNames);
        }

        private void UploadFiles(string[] files)
        {
            if (files == null || _files.IsBusy)
                return;

            if (files.Any(Directory.Exists))
                CustomMessageBox.Show("Only files can be uploaded. Open the folder and pick the files in it.", "Upload");
            foreach (var file in files.Where(File.Exists))
            {
                if (!UploadFile(file))
                    break;
            }

            RefreshFolder();
        }

        private bool UploadFile(string ofdFileName)
        {
            var name = Path.GetFileName(ofdFileName);
            var fn = treeView1.SelectedNode.FullPath + "/" + name;
            return Work("Uploading " + name, (cancel, prd) =>
            {
                _mavftp.UploadFile(fn, ofdFileName, cancel);
                if (cancel.IsCancellationRequested)
                    return;

                prd.UpdateProgressAndStatus(-1, "Checking the copy");
                uint crc = 0;
                _mavftp.kCmdCalcFileCRC32(fn, ref crc, cancel);
                var crc32a = MAVFtp.crc_crc32(0, File.ReadAllBytes(ofdFileName));
                if (crc32a != crc)
                {
                    throw new BadCrcException("The copy on the vehicle isn't the same as the file. Upload it again.");
                }
            });
        }

        private void DeleteToolStripMenuItem_Click(object sender, EventArgs e)
        {
            var items = listView1.SelectedItems.Cast<ListViewItem>().ToList();
            if (items.Count == 0)
                return;

            // a folder is deleted with everything in it
            bool folders = items.Any(FileBrowser.IsFolder);
            var what = items.Count > 1
                ? "these " + items.Count + (folders ? " files and folders, with everything in the folders," : " files")
                : folders ? "the folder " + items[0].Text + " and everything in it" : items[0].Text;
            if (CustomMessageBox.Show("Delete " + what + " from the vehicle? This can't be undone.",
                    "Delete", MessageBoxButtons.YesNo) != (int)DialogResult.Yes)
                return;

            foreach (ListViewItem listView1SelectedItem in items)
            {
                string fullName = ((DirectoryInfo)listView1SelectedItem.Tag).FullName;
                string text = listView1SelectedItem.Text;
                bool isDirectory = FileBrowser.IsFolder(listView1SelectedItem);
                bool goOn = Work("Deleting " + text, (cancel, prd) =>
                {
                    bool success;
                    // the vehicle only removes an empty folder, so a folder's contents go first
                    lock (_mavftp)
                        success = isDirectory
                            ? _mavftp.RemoveDirectoryRecursive(fullName + "/" + text, cancel)
                            : _mavftp.kCmdRemoveFile(fullName + "/" + text, cancel);
                    if (!success && !cancel.IsCancellationRequested)
                        throw new IOException("The vehicle didn't delete " + text);
                });
                if (!goOn)
                    break;
            }

            RefreshFolder();
        }

        private void RenameToolStripMenuItem_Click(object sender, EventArgs e)
        {
            listView1.SelectedItems[0].BeginEdit();
        }

        private void ListView1_AfterLabelEdit(object sender, LabelEditEventArgs e)
        {
            if (e.Label == null)
                return;

            e.CancelEdit = true;
            var selectedNodeFullPath = treeView1.SelectedNode.FullPath;
            var text = listView1.Items[e.Item].Text;
            string label = e.Label;
            if (label.Trim().Length == 0 || label == text)
                return;

            Work("Renaming " + text, (cancel, prd) =>
            {
                if (!_mavftp.kCmdRename(selectedNodeFullPath + "/" + text,
                        selectedNodeFullPath + "/" + label, cancel) && !cancel.IsCancellationRequested)
                    throw new IOException("The vehicle didn't rename " + text);
            });
            RefreshFolder();
        }

        private void NewFolderToolStripMenuItem_Click(object sender, EventArgs e)
        {
            string folder = "";
            if (InputBox.Show("New Folder", "Name of the folder", ref folder) != DialogResult.OK || folder.Trim().Length == 0)
                return;

            string fullPath = treeView1.SelectedNode.FullPath;
            Work("Making the folder " + folder, (cancel, prd) =>
            {
                if (!_mavftp.kCmdCreateDirectory(fullPath + "/" + folder, cancel) && !cancel.IsCancellationRequested)
                    throw new IOException("The vehicle didn't make the folder");
            });
            RefreshFolder();
        }

        private void GetCRC32ToolStripMenuItem_Click(object sender, EventArgs e)
        {
            uint? crc = null;
            string fullPath = treeView1.SelectedNode.FullPath;
            string text = listView1.SelectedItems[0].Text;
            Work("Getting the checksum of " + text, (cancel, prd) =>
            {
                var sum = 0u;
                if (_mavftp.kCmdCalcFileCRC32(fullPath + "/" + text, ref sum, cancel))
                    crc = sum;
                else if (!cancel.IsCancellationRequested)
                    throw new IOException("The vehicle didn't answer");
            });

            if (crc != null)
                CustomMessageBox.Show(text + ": 0x" + crc.Value.ToString("X8"), "Checksum (CRC32)");
        }

        private void MavFTPUI_Load(object sender, EventArgs e)
        {
            PopulateTreeView();
        }

        // Default drive letter used for the FUSE mount
        private const string DefaultMountPoint = "M:\\";

        private void BtnMountFuse_Click(object sender, EventArgs e)
        {
            if (MavFtpDokan.IsMounted)
            {
                // Unmount
                try
                {
                    MavFtpDokan.Unmount(DefaultMountPoint);
                    _files.Say("The drive has been unmounted.");
                }
                catch (Exception ex)
                {
                    log.Error("Unmount error", ex);
                    CustomMessageBox.Show("Failed to unmount: " + ex.Message);
                }
            }
            else
            {
                // Ask user for mount point
                string mountPoint = DefaultMountPoint;
                var dr = InputBox.Show("Mount Point", "Enter drive letter or path (e.g. M:\\)", ref mountPoint);
                if (dr != DialogResult.OK)
                    return;

                try
                {
                    MavFtpDokan.Mount(_mavftp, mountPoint);
                    _files.Say("The vehicle's files are at " + mountPoint);
                }
                catch (Exception ex)
                {
                    log.Error("Mount error", ex);
                    CustomMessageBox.Show("Failed to mount: " + ex.Message + "\n\nMake sure Dokan driver is installed.");
                }
            }

            ShowMounted();
        }

        // one mounted stays so after the page has gone
        private void ShowMounted()
        {
            btnMountFuse.Text = MavFtpDokan.IsMounted ? "Unmount Drive" : "Mount as Drive";
        }
    }
}