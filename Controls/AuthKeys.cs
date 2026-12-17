using MissionPlanner.Controls.Logs;
using MissionPlanner.Mavlink;
using MissionPlanner.Utilities;
using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    public partial class AuthKeys : CardWindow
    {
        private readonly DataGridViewTextBoxColumn _delete = new DataGridViewTextBoxColumn {Width = 36, ReadOnly = true};
        private SettingsRow _phraseRow;
        private string _name = "", _phrase = "", _using = "", _signed = "";

        public AuthKeys()
        {
            InitializeComponent();
            BuildWindow();

            LoadKeys();
            UpdateLoadFailedState();
            Shown += AuthKeys_Shown;

            timer1.Interval = 190;
            timer1.Start();
        }

        private void BuildWindow()
        {
            var link = new SettingsCard(null, "A vehicle that has a key only obeys messages signed with it, except over USB, where you can always give it " +
                                              "another or none. Give it a key with Use, below.");
            link.Add("Key in use", Cell.Value(() => _using), Cell.Of(but_disablesigning));
            link.Add("Signed messages received", Cell.Value(() => _signed));

            var add = (ButtonCell) Cell.Of(but_add, 84);
            add.Tone = ButtonTone.Main;
            var key = new SettingsCard("New key");
            key.Add("Name", new TextCell(() => _name, a => _name = a) {Width = 260});
            _phraseRow = key.Add("Passphrase", new TextCell(() => _phrase, a =>
            {
                _phrase = a;
                ShowStrength();
            }) {Width = 260});
            key.Add("", add);
            ShowStrength();

            dataGridView1.Columns.Add(_delete);
            dataGridView1.RowHeadersVisible = false;
            dataGridView1.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            dataGridView1.CellClick += DeleteClicked;
            // the Delete key
            dataGridView1.UserDeletingRow += (s, e) => e.Cancel = !ConfirmDelete(e.Row.Cells[FName.Index].Value.ToString());
            FName.ReadOnly = true;
            FName.Width = 160;
            Use.Width = 72;
            Use.HeaderText = "";
            var look = TableLook.Of(dataGridView1);
            look.EmptyText = () => "No keys yet";
            look.Column(Key).Dim = true;
            look.Column(_delete).Icon = CellIcon.Delete;

            Page.Add(link, 0);
            Page.Add(key, 8);
            Page.Add(new CardText("Keys", 10.5F, FontStyle.Bold), 14);
            Page.Add(new ControlRow(dataGridView1, 148), 8);
            Page.FillsDown = true;
            SetUp(620);
            timer1.Tick += (s, e) => link.RefreshLive();
        }

        private void ShowStrength()
        {
            int score = _phrase.Length == 0 ? 100 : Strength(_phrase);
            // each on one line: it changes as Add is pressed, which is to stay under the pointer
            _phraseRow.Hint = _phrase.Length == 0 ? "12 or more letters, digits and symbols"
                : score <= 40 ? "Weak: a longer one with digits is better" : score <= 60 ? "Good" : "Strong";
            _phraseRow.Tone = score <= 40 ? StatusTone.Warning : StatusTone.Info;
        }

        private void DeleteClicked(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex != _delete.Index || MAVAuthKeys.LoadFailed)
                return;
            var name = dataGridView1[FName.Index, e.RowIndex].Value.ToString();
            if (!ConfirmDelete(name))
                return;

            MAVAuthKeys.Keys.Remove(name);
            Save();
            LoadKeys();
        }

        private static bool ConfirmDelete(string name)
        {
            return CustomMessageBox.Show("Delete the key " + name + "? A vehicle that has it can then only be reached over USB, or with the same " +
                                         "passphrase again.", "MAVLink Signing", MessageBoxButtons.YesNo) == (int)DialogResult.Yes;
        }

        private void UpdateLoadFailedState()
        {
            but_add.Enabled = !MAVAuthKeys.LoadFailed;
            but_save.Enabled = !MAVAuthKeys.LoadFailed;
            dataGridView1.AllowUserToDeleteRows = !MAVAuthKeys.LoadFailed;
        }

        private void AuthKeys_Shown(object sender, EventArgs e)
        {
            if (!MAVAuthKeys.LoadFailed)
                return;

            if (CustomMessageBox.Show(
                    "Could not load the saved signing keys:\n" + MAVAuthKeys.LoadError +
                    "\n\nThe file has not been overwritten. If you can restore the original network adapter or computer, do that and restart Mission Planner.\n\n" +
                    "Otherwise, set the unreadable file aside (it is renamed, not deleted) and start with an empty key list?",
                    "Signing keys", MessageBoxButtons.YesNo) != (int)DialogResult.Yes)
                return;

            try
            {
                var moved = MAVAuthKeys.SetAsideUnreadableKeys();
                LoadKeys();
                UpdateLoadFailedState();
                if (MAVAuthKeys.LoadFailed)
                    CustomMessageBox.Show("Could not load the signing keys: " + MAVAuthKeys.LoadError);
                else if (moved != null)
                    CustomMessageBox.Show("The unreadable key file was renamed to " + moved);
            }
            catch (Exception ex)
            {
                CustomMessageBox.Show("Could not set the key file aside: " + ex.Message);
            }
        }

        private void but_save_Click(object sender, EventArgs e)
        {
            Save();
        }

        private void LoadKeys()
        {
            dataGridView1.Rows.Clear();
            foreach (var authKey in MAVAuthKeys.Keys)
            {
                int row = dataGridView1.Rows.Add();
                dataGridView1[FName.Index, row].Value = authKey.Key;
                dataGridView1[Key.Index, row].Value = Convert.ToBase64String(authKey.Value.Key);
            }
        }

        private void Save()
        {
            try
            {
                MAVAuthKeys.Save();
            }
            catch (Exception ex)
            {
                CustomMessageBox.Show("Could not save signing keys: " + ex.Message);
            }
        }

        private void dataGridView1_CellContentClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.ColumnIndex == Use.Index && e.RowIndex >= 0)
            {
                MainV2.comPort.setupSigning(MainV2.comPort.MAV.sysid, MainV2.comPort.MAV.compid, "",
                    Convert.FromBase64String(dataGridView1[Key.Index, e.RowIndex].Value.ToString()));
            }
        }

        private void but_add_Click(object sender, EventArgs e)
        {
            var problem = _name.Trim().Length == 0 || _phrase.Length == 0 ? "Give the key a name and a passphrase"
                : MAVAuthKeys.Keys.ContainsKey(_name.Trim()) ? "There is a key of this name already" : null;
            if (problem != null)
            {
                _phraseRow.Hint = problem;
                _phraseRow.Tone = StatusTone.Error;
                return;
            }

            MAVAuthKeys.AddKey(_name.Trim(), _phrase);
            Save();
            LoadKeys();
            _name = _phrase = "";
            ShowStrength();
        }

        // how hard a passphrase is to guess: up to 40 is weak, and over 60 strong
        private static int Strength(string input)
        {
            var n = 0;
            int score = 0;
            var len = input.Length;

            // chars
            score += len * 4;
            // upper
            n = input.Count(c => char.IsUpper(c));
            if(n > 0)
            score += (len - n) * 2;
            // lower
            n = input.Count(c => char.IsLower(c));
            if (n > 0)
                score += (len - n) * 2;
            //number
            n = input.Count(c => char.IsNumber(c));
            if (n > 0)
                score +=  n * 4;
            //symbols
            n = input.Count(c => char.IsSymbol(c) || char.IsPunctuation(c));
            if (n > 0)
                score += n * 6;
            //middle number or symbol
            n = input.Skip(1).Take(len - 2).Count(c => char.IsSymbol(c) || char.IsPunctuation(c) ||  char.IsNumber(c));
            if (n > 0)
                score += n * 2;
            // letters only
            n = input.Count(c => char.IsLetter(c));
            score += len == n ? -len : 0;
            // numbers only
            n = input.Count(c => char.IsNumber(c));
            score += len == n ? -len : 0;
            return score;
        }

        private void dataGridView1_UserDeletedRow(object sender, DataGridViewRowEventArgs e)
        {
            MAVAuthKeys.Keys.Remove(e.Row.Cells[FName.Index].Value.ToString());
            Save();
        }

        private void dataGridView1_RowsAdded(object sender, DataGridViewRowsAddedEventArgs e)
        {
            dataGridView1[Use.Index, e.RowIndex].Value = "Use";
        }

        private void but_disablesigning_Click(object sender, EventArgs e)
        {
            MainV2.comPort.setupSigning(MainV2.comPort.MAV.sysid, MainV2.comPort.MAV.compid, "");
        }

        private void timer1_Tick(object sender, EventArgs e)
        {
            var name = MainV2.comPort.MAV.signing ? "One that isn't here" : "None";
            var key = MainV2.comPort.MAV.signingKey;
            if (key != null)
            {
                foreach (var authKey in MAVAuthKeys.Keys)
                {
                    if (authKey.Value.Key.ByteArraysEqual(key))
                    {
                        name = authKey.Key;
                        break;
                    }
                }
            }
            
            _using = name;
            _signed = MainV2.comPort.Mavlink2Signed.ToString();
        }
    }
}
