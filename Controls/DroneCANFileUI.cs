using log4net;
using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using DroneCAN;

namespace MissionPlanner.Controls
{
    public partial class DroneCANFileUI : UserControl
    {
        private static readonly ILog log =
            LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private readonly DroneCAN.DroneCAN _can;
        private readonly byte _nodeid;
        private readonly FileBrowser _files;

        public DroneCANFileUI(DroneCAN.DroneCAN can, byte nodeid)
        {
            _can = can;
            _nodeid = nodeid;
            InitializeComponent();

            _files = new FileBrowser(this, splitContainer1, treeView1, listView1, toolStripStatusLabel1, "Node " + nodeid,
                async node => await ListFolder(node).ConfigureAwait(true));
            _files.Add(downloadToolStripMenuItem, Needs.Files, new MyButton(), "Copy the files picked to this computer");
            _files.Add(uploadToolStripMenuItem, Needs.Nothing, new SecondaryButton(),
                "Copy files from this computer to this folder. They can be dropped on the list too.");

            ThemeManager.ApplyThemeTo(this);

            treeView1.PathSeparator = "/";
        }

        private async void PopulateTreeView()
        {
            treeView1.Nodes.Clear();

            TreeNode rootNode = new TreeNode("") { Tag = new DirectoryInfo(@"/", _can, _nodeid) };
            treeView1.Nodes.Add(rootNode);
            await ListFolder(rootNode).ConfigureAwait(true);
            if (!IsDisposed)
                rootNode.Expand();
        }

        // what is in a folder, unless another has been picked by the time it has come
        private async Task ListFolder(TreeNode node)
        {
            _files.StartListing(node);

            DirectoryInfo nodeDirInfo = (DirectoryInfo)node.Tag;
            string failure = null;
            var dirs = new DirectoryInfo[0];
            IEnumerable<DroneCAN.DroneCAN.DroneCANFileInfo> files = new DroneCAN.DroneCAN.DroneCANFileInfo[0];
            try
            {
                dirs = await nodeDirInfo.GetDirectories().ConfigureAwait(true);
                files = await nodeDirInfo.GetFiles().ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                log.Error(ex);
                failure = "The node didn't list this folder: " + ex.Message;
            }

            if (IsDisposed || !_files.IsListing(node))
                return;

            // a node gives no size
            _files.EndListing(dirs.Select(a => (a.Name, (object)a)),
                dirs.Select(a => new FileRow(a.Name, true, null, null, nodeDirInfo))
                    .Concat(files.Select(a => new FileRow(a.Name, false, a.Size > 0 ? a.Size : (ulong?)null, null, nodeDirInfo))), failure);
        }

        [Serializable]
        public class DirectoryInfo : FileSystemInfo
        {
            private readonly DroneCAN.DroneCAN _can;
            private readonly byte _nodeid;
            private List<DroneCAN.DroneCAN.DroneCANFileInfo> cache;

            public DirectoryInfo(string dir, DroneCAN.DroneCAN can, byte nodeid)
            {
                _can = can;
                _nodeid = nodeid;
                FullPath = dir;
            }

            public override string Name
            {
                get { return Path.GetFileName(FullPath); }
            }

            public override bool Exists => true;

            public override void Delete()
            {

            }

            public async Task<DirectoryInfo[]> GetDirectories()
            {
                // rerequest every time
                await Task.Run(() =>
                {
                    lock (_can)
                    {
                        if (!Answers())
                            throw new TimeoutException("it doesn't answer. Many nodes have no files.");
                        cache = _can.FileGetDirectoryEntrys(_nodeid, FullPath);
                    }
                }).ConfigureAwait(true);
                return cache.Where(a => a.isDirectory && a.Name != "." && a.Name != "..")
                    .Select(a => new DirectoryInfo(a.FullName, _can, _nodeid)).ToArray();
            }

            // whether the node says anything of the folder: the library goes on asking one that doesn't, for a thousand files
            private bool Answers()
            {
                using (var heard = new ManualResetEventSlim())
                {
                    DroneCAN.DroneCAN.MessageRecievedDel listen = (frame, msg, id) =>
                    {
                        if (frame.SourceNode == _nodeid && msg is DroneCAN.DroneCAN.uavcan_protocol_file_GetDirectoryEntryInfo_res)
                            heard.Set();
                    };
                    var first = new DroneCAN.DroneCAN.uavcan_protocol_file_GetDirectoryEntryInfo_req
                    {
                        directory_path = new DroneCAN.DroneCAN.uavcan_protocol_file_Path
                            {path = Encoding.ASCII.GetBytes(FullPath), path_len = (byte)FullPath.Length},
                        entry_index = 0
                    };

                    _can.MessageReceived += listen;
                    try
                    {
                        for (int i = 0; i < 3; i++)
                        {
                            _can.WriteToStreamSLCAN(_can.PackageMessageSLCAN(_nodeid, 30, _can.TransferID++, first));
                            if (heard.Wait(1500))
                                return true;
                        }

                        return false;
                    }
                    finally
                    {
                        _can.MessageReceived -= listen;
                    }
                }
            }

            public async Task<IEnumerable<DroneCAN.DroneCAN.DroneCANFileInfo>> GetFiles()
            {
                if (cache == null)
                    await GetDirectories();

                // rerequest every time
                return cache.Where(a => !a.isDirectory);
            }
        }

        // does something with the node's files, under a window that says what. Whether it wasn't given up by its X; what goes
        // wrong is told by the window
        private bool Work(string what, Action<CancellationToken> work)
        {
            toolStripStatusLabel1.Text = what;
            var cancel = new CancellationTokenSource();
            using (var prd = new PlainWorkDialog(what))
            {
                prd.doWorkArgs.CancelRequestChanged += (o, args) => cancel.Cancel();
                prd.DoWork += iprd =>
                {
                    work(cancel.Token);
                    iprd.doWorkArgs.CancelAcknowledged = cancel.IsCancellationRequested;
                };
                prd.RunBackgroundOperationAsync();
            }

            toolStripStatusLabel1.Text = "Ready";
            return !cancel.IsCancellationRequested;
        }

        private void ListView1_DragDrop(object sender, DragEventArgs e)
        {
            // later, as what they are dragged from waits for this to return
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            BeginInvoke((Action)(() => UploadFiles(files)));
        }

        private void DownloadToolStripMenuItem_Click(object sender, EventArgs e)
        {
            foreach (var listView1SelectedItem in listView1.SelectedItems.Cast<ListViewItem>().Where(a => !FileBrowser.IsFolder(a)).ToList())
            {
                SaveFileDialog sfd = new SaveFileDialog();
                sfd.FileName = listView1SelectedItem.Text;
                sfd.RestoreDirectory = true;
                sfd.OverwritePrompt = true;
                if (sfd.ShowDialog() != DialogResult.OK)
                    return;

                var path = treeView1.SelectedNode.FullPath + "/" + listView1SelectedItem.Text;
                bool goOn = Work("Downloading " + listView1SelectedItem.Text, cancel =>
                {
                    using (var file = File.Create(sfd.FileName))
                        _can.FileRead(_nodeid, path, file, cancel);
                    // not the part of it that had come
                    if (cancel.IsCancellationRequested)
                        File.Delete(sfd.FileName);
                });
                if (!goOn)
                    return;
            }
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

            foreach (var ofdFileName in files.Where(File.Exists))
            {
                var fn = treeView1.SelectedNode.FullPath + "/" + Path.GetFileName(ofdFileName);
                bool goOn = Work("Uploading " + Path.GetFileName(ofdFileName), cancel =>
                {
                    using (var file = File.OpenRead(ofdFileName))
                        _can.FileWrite(_nodeid, fn, file, cancel);
                });
                if (!goOn)
                    break;
            }

            _files.Open(treeView1.SelectedNode);
        }

        private void MavFTPUI_Load(object sender, EventArgs e)
        {
            PopulateTreeView();
        }
    }
}
