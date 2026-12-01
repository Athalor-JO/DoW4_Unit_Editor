using DoW4UnitEditor.Core;

namespace DoW4UnitEditor.UI;

/// <summary>Phase 3: browse and edit factions, units, buildings, research and upgrades; apply to the game.</summary>
public sealed class MainForm : Form
{
    readonly AppSettings settings = AppSettings.Load();
    ModManager mods;

    // data
    List<RawObject> originals;
    string dataVersion;
    Dictionary<string, Faction> orig;      // linked original values
    Dictionary<string, Faction> prev;      // linked values after the change list
    ChangeEngine.Result engine;
    string engineError;
    HashSet<string> changedNames = new();
    ChangeEngine.ObjIndex groupIndex;

    // change list / profile
    List<Change> changes = new();
    string profilePath;
    bool dirty;

    // selection
    string currentKey;
    object selected; // Unit/Building/Research/Upgrade from 'prev'

    // ---------- controls
    readonly MenuStrip menu = new();
    readonly TextBox txtFolder = new() { ReadOnly = true, Dock = DockStyle.Fill };
    readonly Button btnBrowse = new() { Text = "Browse…", AutoSize = true };
    readonly Label lblVersion = new() { AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(8, 6, 0, 0) };
    readonly Label lblMods = new() { AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(12, 6, 0, 0), Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
    readonly Button btnApply = new() { Text = "Apply to game", AutoSize = true, Enabled = false, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
    readonly Button btnRestore = new() { Text = "Restore originals", AutoSize = true, Enabled = false };

    readonly FlowLayoutPanel factionPanel = new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(6) };

    readonly TabControl tabs = new() { Dock = DockStyle.Fill };
    readonly TextBox txtFilter = new() { Dock = DockStyle.Top, PlaceholderText = "Filter…" };
    readonly CheckBox chkVariants = new() { Text = "Show all variants (campaign, Last Stand, templates)", Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(4) };
    readonly ListView lvUnits = MakeList("Unit", "Variant", "Cost", "Squad");
    readonly ListView lvBuildings = MakeList("Building", "Cost", "Health");
    readonly ListView lvResearch = MakeList("Research", "Cost", "Time", "Where");
    readonly ListView lvUpgrades = MakeList("Upgrade", "Cost", "Time", "Slot");

    readonly Label lblTitle = new() { Dock = DockStyle.Top, Font = new Font("Segoe UI", 13f, FontStyle.Bold), Height = 32, Padding = new Padding(4, 4, 0, 0) };
    readonly Label lblId = new() { Dock = DockStyle.Top, ForeColor = SystemColors.GrayText, Height = 20, Padding = new Padding(6, 0, 0, 0) };
    readonly Label lblHint = new()
    {
        Dock = DockStyle.Bottom, Height = 22, ForeColor = SystemColors.GrayText, Padding = new Padding(6, 3, 0, 0),
        Text = "Double-click a value to change it; enter the original value to undo. Click a faction tile for faction-wide changes.",
    };
    readonly DataGridView grid = new()
    {
        Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
        RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.CellSelect, MultiSelect = false,
        BackgroundColor = SystemColors.Window, BorderStyle = BorderStyle.None,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2,
    };

    readonly StatusStrip status = new();
    readonly ToolStripStatusLabel lblStatus = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    readonly ToolStripStatusLabel lblChanges = new() { BorderSides = ToolStripStatusLabelBorderSides.Left };
    readonly ToolStripProgressBar progress = new() { Visible = false, Width = 220 };

    static readonly Color ChangedBack = Color.FromArgb(255, 243, 176);
    static readonly Color GroupBack = Color.FromArgb(232, 236, 242);

    static readonly (string key, string label, Color color)[] FactionTiles =
    {
        ("spm", "Space Marines", Color.FromArgb(40, 70, 130)),
        ("ork", "Orks", Color.FromArgb(60, 110, 45)),
        ("nec", "Necrons", Color.FromArgb(30, 120, 100)),
        ("adm", "Adeptus Mechanicus", Color.FromArgb(150, 40, 40)),
        ("imp", "Imperial Guard", Color.FromArgb(110, 95, 55)),
        ("all", "All factions", Color.FromArgb(70, 70, 70)),
    };

    public MainForm()
    {
        Text = "DoW4 Unit Editor (unofficial)";
        Width = 1450; Height = 900;
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 9.5f);

        // ---------- menu
        var mProfile = new ToolStripMenuItem("&Profile");
        mProfile.DropDownItems.Add(new ToolStripMenuItem("&New", null, (_, _) => NewProfile()));
        mProfile.DropDownItems.Add(new ToolStripMenuItem("&Open…", null, (_, _) => OpenProfile()) { ShortcutKeys = Keys.Control | Keys.O });
        mProfile.DropDownItems.Add(new ToolStripMenuItem("&Save", null, (_, _) => SaveProfile(false)) { ShortcutKeys = Keys.Control | Keys.S });
        mProfile.DropDownItems.Add(new ToolStripMenuItem("Save &as…", null, (_, _) => SaveProfile(true)));
        mProfile.DropDownItems.Add(new ToolStripSeparator());
        mProfile.DropDownItems.Add(new ToolStripMenuItem("&Edit change list…", null, (_, _) => EditChangeList()) { ShortcutKeys = Keys.Control | Keys.E });
        mProfile.DropDownItems.Add(new ToolStripMenuItem("&Preview changes…", null, (_, _) => PreviewChanges()) { ShortcutKeys = Keys.Control | Keys.P });
        var mGame = new ToolStripMenuItem("&Game");
        mGame.DropDownItems.Add(new ToolStripMenuItem("&Apply changes to game", null, (_, _) => _ = ApplyAsync()));
        mGame.DropDownItems.Add(new ToolStripMenuItem("&Restore original files", null, (_, _) => _ = RestoreAsync()));
        mGame.DropDownItems.Add(new ToolStripSeparator());
        mGame.DropDownItems.Add(new ToolStripMenuItem("Choose game &folder…", null, (_, _) => BrowseFolder()));
        mGame.DropDownItems.Add(new ToolStripMenuItem("Re&scan game data", null, (_, _) => _ = ScanAsync()));
        mGame.DropDownItems.Add(new ToolStripMenuItem("Open tool &folder", null, (_, _) => OpenFolder(AppSettings.AppFolder)));
        menu.Items.Add(mProfile);
        menu.Items.Add(mGame);
        MainMenuStrip = menu;

        // ---------- top bar
        var top = new TableLayoutPanel { Dock = DockStyle.Top, Height = 40, ColumnCount = 7, Padding = new Padding(6) };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 5; i++) top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.Controls.Add(new Label { Text = "Game folder:", AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 6, 0, 0) }, 0, 0);
        top.Controls.Add(txtFolder, 1, 0);
        top.Controls.Add(btnBrowse, 2, 0);
        top.Controls.Add(lblVersion, 3, 0);
        top.Controls.Add(lblMods, 4, 0);
        top.Controls.Add(btnApply, 5, 0);
        top.Controls.Add(btnRestore, 6, 0);
        btnBrowse.Click += (_, _) => BrowseFolder();
        btnApply.Click += (_, _) => _ = ApplyAsync();
        btnRestore.Click += (_, _) => _ = RestoreAsync();

        // ---------- faction tiles
        foreach (var (key, label, color) in FactionTiles)
        {
            var b = new Button
            {
                Text = label, Tag = key, Width = 170, Height = 64, FlatStyle = FlatStyle.Flat,
                BackColor = color, ForeColor = Color.White, Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
                Margin = new Padding(0, 0, 0, 8), Enabled = false,
            };
            b.FlatAppearance.BorderColor = color;
            b.Click += (_, _) => SelectFaction(key);
            factionPanel.Controls.Add(b);
        }

        // ---------- lists
        AddTab("Units", lvUnits);
        AddTab("Buildings", lvBuildings);
        AddTab("Research", lvResearch);
        AddTab("Upgrades", lvUpgrades);
        txtFilter.TextChanged += (_, _) => FillLists();
        chkVariants.CheckedChanged += (_, _) => FillLists();
        foreach (var lv in new[] { lvUnits, lvBuildings, lvResearch, lvUpgrades })
            lv.SelectedIndexChanged += (s, _) => ShowSelected((ListView)s);
        var middle = new Panel { Dock = DockStyle.Fill };
        middle.Controls.Add(tabs);
        middle.Controls.Add(txtFilter);
        middle.Controls.Add(chkVariants);

        // ---------- detail grid
        grid.Columns.Add("prop", "Property");
        grid.Columns.Add("value", "Value (skirmish)");
        grid.Columns.Add("orig", "Original");
        grid.Columns.Add("note", "Note");
        grid.Columns[0].FillWeight = 30; grid.Columns[1].FillWeight = 22; grid.Columns[2].FillWeight = 14; grid.Columns[3].FillWeight = 40;
        grid.Columns[0].ReadOnly = grid.Columns[2].ReadOnly = grid.Columns[3].ReadOnly = true;
        foreach (DataGridViewColumn c in grid.Columns) c.SortMode = DataGridViewColumnSortMode.NotSortable;
        grid.CellEndEdit += Grid_CellEndEdit;
        grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0 && e.ColumnIndex == 1 && grid.Rows[e.RowIndex].Tag is EditSpec) grid.BeginEdit(true); };
        var right = new Panel { Dock = DockStyle.Fill };
        right.Controls.Add(grid);
        right.Controls.Add(lblHint);
        right.Controls.Add(lblId);
        right.Controls.Add(lblTitle);

        // ---------- layout
        var split = new SplitContainer { Dock = DockStyle.Fill, SplitterDistance = 460, FixedPanel = FixedPanel.Panel1 };
        split.Panel1.Controls.Add(middle);
        split.Panel2.Controls.Add(right);
        var leftHost = new Panel { Dock = DockStyle.Left, Width = 190 };
        leftHost.Controls.Add(factionPanel);
        var footer = new Label
        {
            Dock = DockStyle.Bottom, Height = 22, ForeColor = SystemColors.GrayText, Padding = new Padding(8, 3, 0, 0),
            Text = "Unofficial fan tool, not affiliated with KING Art, Deep Silver or Games Workshop. Modified files are for skirmish/campaign only – restore originals before playing online.",
        };
        status.Items.Add(lblStatus);
        status.Items.Add(lblChanges);
        status.Items.Add(progress);

        Controls.Add(split);
        Controls.Add(leftHost);
        Controls.Add(top);
        Controls.Add(menu);
        Controls.Add(footer);
        Controls.Add(status);

        Shown += async (_, _) => await StartupAsync();
        FormClosing += MainForm_FormClosing;
    }

    static ListView MakeList(params string[] cols)
    {
        var lv = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false };
        int i = 0;
        foreach (var c in cols) lv.Columns.Add(c, i++ == 0 ? 210 : 80);
        return lv;
    }

    void AddTab(string title, ListView lv)
    {
        var page = new TabPage(title);
        page.Controls.Add(lv);
        tabs.TabPages.Add(page);
    }

    void SetStatus(string text) => lblStatus.Text = text;

    static void OpenFolder(string path)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = path, UseShellExecute = true }); }
        catch { }
    }

    // ================================================================= startup / scan

    async Task StartupAsync()
    {
        LoadAutosave();
        if (!AppSettings.LooksLikeGameFolder(settings.GameFolder) && SteamLocator.FindGameFolder() is string found)
        {
            settings.GameFolder = found;
            settings.Save();
        }
        if (!AppSettings.LooksLikeGameFolder(settings.GameFolder))
        {
            SetStatus("Choose your Dawn of War IV folder (the one containing version.txt).");
            return;
        }
        txtFolder.Text = settings.GameFolder;
        mods = new ModManager(settings.GameFolder);
        UpdateModsLabel();
        var gameVersion = DumpIO.ReadGameVersion(settings.GameFolder);
        if (File.Exists(AppSettings.CachePath))
        {
            SetStatus("Loading cached data…");
            var (ver, objs) = await Task.Run(() => DumpIO.Read(AppSettings.CachePath));
            if (ver == gameVersion)
            {
                await UseDataAsync(ver, objs);
                return;
            }
            MessageBox.Show(this, "The game was updated since the last scan. The data will be read again." +
                (mods.ModsActive ? "\n\nYour applied changes may have been overwritten by the update – apply them again after the scan." : ""),
                "Game updated", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        await ScanAsync();
    }

    void BrowseFolder()
    {
        using var dlg = new FolderBrowserDialog { Description = "Select the Dawn of War IV folder (contains version.txt)", UseDescriptionForTitle = true };
        if (AppSettings.LooksLikeGameFolder(settings.GameFolder)) dlg.SelectedPath = settings.GameFolder;
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        if (!AppSettings.LooksLikeGameFolder(dlg.SelectedPath))
        {
            MessageBox.Show(this, "That doesn't look like the Dawn of War IV folder.\nIt must contain version.txt and an Addressables folder.\n\nIn Steam: right-click the game → Manage → Browse local files.",
                "Wrong folder", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        settings.GameFolder = dlg.SelectedPath;
        settings.Save();
        txtFolder.Text = dlg.SelectedPath;
        mods = new ModManager(settings.GameFolder);
        UpdateModsLabel();
        _ = ScanAsync();
    }

    async Task ScanAsync()
    {
        var folder = settings.GameFolder;
        if (!AppSettings.LooksLikeGameFolder(folder)) return;
        mods ??= new ModManager(folder);
        SetBusy(true);
        var prog = new Progress<(int done, int total, string current)>(p =>
        {
            progress.Maximum = Math.Max(1, p.total);
            progress.Value = Math.Min(p.done, progress.Maximum);
            SetStatus($"Reading bundles {p.done}/{p.total}  {p.current}");
        });
        try
        {
            var version = DumpIO.ReadGameVersion(folder);
            var mm = mods;
            var result = await Task.Run(() => new Scanner().Scan(folder, mm.OriginalPath, prog, CancellationToken.None));
            SetStatus("Saving cache…");
            await Task.Run(() => DumpIO.Write(AppSettings.CachePath, version, result.Objects, result.Skipped));
            if (result.Errors.Count > 0)
                File.WriteAllLines(Path.Combine(AppSettings.AppFolder, "scan_errors.txt"), result.Errors);
            await UseDataAsync(version, result.Objects);
            if (result.Errors.Count > 0)
                SetStatus(lblStatus.Text + $"   ({result.Errors.Count} read errors, see scan_errors.txt)");
        }
        catch (Exception e)
        {
            MessageBox.Show(this, "Reading the game data failed:\n\n" + e.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            SetStatus("Scan failed.");
        }
        finally
        {
            SetBusy(false);
        }
    }

    void SetBusy(bool busy)
    {
        progress.Visible = busy;
        btnBrowse.Enabled = !busy;
        menu.Enabled = !busy;
        btnApply.Enabled = !busy && originals != null;
        btnRestore.Enabled = !busy && mods?.ModsActive == true;
        UseWaitCursor = busy;
    }

    async Task UseDataAsync(string version, List<RawObject> objs)
    {
        SetStatus("Linking data…");
        originals = objs;
        dataVersion = version;
        orig = await Task.Run(() => Linker.Link(objs));
        groupIndex = await Task.Run(() => new ChangeEngine.ObjIndex(objs));
        lblVersion.Text = "Game " + (version?.Split('\n').LastOrDefault() ?? "?");
        foreach (Button b in factionPanel.Controls) b.Enabled = true;
        btnApply.Enabled = true;
        Recompute();
        int units = orig.Values.Sum(f => f.Units.Values.Count(u => u.Playable));
        if (engineError == null)
            SetStatus($"{objs.Count} data objects loaded – {units} playable units. Pick a faction.");
        SelectFaction(currentKey ?? "spm");
    }

    // ================================================================= change list

    void Recompute()
    {
        if (originals == null) { UpdateChangeLabel(); return; }
        try
        {
            // lenient: lines that no longer work (old profiles, removed fields) are skipped and reported
            engine = ChangeEngine.Apply(changes, originals, lenient: true);
            var merged = originals.Select(o => engine.Modified.TryGetValue((o.Bundle, o.PathId), out var m) ? m : o).ToList();
            prev = engine.Modified.Count == 0 ? orig : Linker.Link(merged);
            changedNames = engine.Modified.Values.Select(m => m.Name).ToHashSet();
            engineError = null;
        }
        catch (ChangeException e)
        {
            engineError = e.Message;
            prev ??= orig;
            SetStatus("Change list error: " + e.Message.Split('\n')[0]);
        }
        UpdateChangeLabel();
    }

    void UpdateChangeLabel()
    {
        var name = profilePath != null ? Path.GetFileNameWithoutExtension(profilePath) : "untitled";
        lblChanges.Text = $"Profile: {name}{(dirty ? "*" : "")} – {changes.Count} change line(s)" +
            (engine != null && engineError == null ? $", {engine.Modified.Count} object(s) in {engine.Bundles.Count()} bundle(s)" : "") +
            (engineError != null ? "  ⚠ error" : "") +
            (engineError == null && engine?.Warnings.Count > 0 ? $"  ⚠ {engine.Warnings.Count} line(s) skipped" : "");
        lblChanges.ForeColor = engineError != null ? Color.Firebrick
            : engine?.Warnings.Count > 0 ? Color.DarkOrange : SystemColors.ControlText;
    }

    void ChangesEdited()
    {
        dirty = true;
        Autosave();
        Recompute();
        FillLists();
        RefreshDetail();
    }

    void UpsertChange(Change c)
    {
        changes.RemoveAll(x => x.Key == c.Key);
        changes.Add(c);
    }

    void Autosave()
    {
        try
        {
            Directory.CreateDirectory(AppSettings.ProfilesFolder);
            File.WriteAllText(AppSettings.AutosavePath, ChangeList.Write(changes, "autosave of the current change list"));
            settings.ProfilePath = profilePath;
            settings.Save();
        }
        catch { }
    }

    void LoadAutosave()
    {
        try
        {
            profilePath = settings.ProfilePath;
            if (File.Exists(AppSettings.AutosavePath))
                changes = ChangeList.Parse(File.ReadAllText(AppSettings.AutosavePath), "autosave");
            dirty = profilePath != null && File.Exists(profilePath)
                && ChangeList.Write(ChangeList.Parse(File.ReadAllText(profilePath), "p")) != ChangeList.Write(changes);
        }
        catch { changes = new List<Change>(); }
        UpdateChangeLabel();
    }

    bool ConfirmDiscard()
    {
        if (!dirty || changes.Count == 0) return true;
        var r = MessageBox.Show(this, "Save the current changes to a profile first?", "Unsaved changes", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        if (r == DialogResult.Cancel) return false;
        if (r == DialogResult.Yes) return SaveProfile(false);
        return true;
    }

    void NewProfile()
    {
        if (!ConfirmDiscard()) return;
        changes = new List<Change>();
        profilePath = null;
        ChangesEdited();
        dirty = false;
        UpdateChangeLabel();
    }

    void OpenProfile()
    {
        if (!ConfirmDiscard()) return;
        Directory.CreateDirectory(AppSettings.ProfilesFolder);
        using var dlg = new OpenFileDialog { InitialDirectory = AppSettings.ProfilesFolder, Filter = "Change lists (*.txt)|*.txt|All files|*.*" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            changes = ChangeList.Parse(File.ReadAllText(dlg.FileName), Path.GetFileName(dlg.FileName));
            profilePath = dlg.FileName;
            ChangesEdited();
            dirty = false;
            UpdateChangeLabel();
            if (engineError != null)
                MessageBox.Show(this, engineError, "Problem in this profile", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            else ShowSkipped("Some lines of this profile are skipped");
        }
        catch (ChangeException e)
        {
            MessageBox.Show(this, e.Message, "Invalid profile", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    void ShowSkipped(string title)
    {
        if (engine == null || engine.Warnings.Count == 0) return;
        MessageBox.Show(this, string.Join("\n", engine.Warnings.Take(15)) + (engine.Warnings.Count > 15 ? $"\n… and {engine.Warnings.Count - 15} more" : "") +
            "\n\nThese lines are ignored when applying. Fix or delete them in Profile → Edit change list.",
            title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    void PreviewChanges()
    {
        if (engine == null) return;
        var lines = new List<string>();
        if (engine.Warnings.Count > 0) { lines.Add("SKIPPED lines:"); lines.AddRange(engine.Warnings.Select(w => "  " + w)); lines.Add(""); }
        lines.Add($"{changes.Count} change line(s) → {engine.Modified.Count} object(s) in {engine.Bundles.Count()} game file(s):");
        lines.AddRange(engine.Log);
        using var dlg = new LogDialog("What the profile changes (nothing is written yet)", lines);
        dlg.ShowDialog(this);
    }

    bool SaveProfile(bool saveAs)
    {
        if (saveAs || profilePath == null)
        {
            Directory.CreateDirectory(AppSettings.ProfilesFolder);
            using var dlg = new SaveFileDialog
            {
                InitialDirectory = AppSettings.ProfilesFolder, Filter = "Change lists (*.txt)|*.txt",
                FileName = profilePath != null ? Path.GetFileName(profilePath) : "my_mod.txt",
            };
            if (dlg.ShowDialog(this) != DialogResult.OK) return false;
            profilePath = dlg.FileName;
        }
        File.WriteAllText(profilePath, ChangeList.Write(changes,
            $"DoW4 Unit Editor profile – game {dataVersion?.Split('\n').LastOrDefault()}\n" +
            "Format: <target> <field> = <value>   (also usable with tools/dow4_mod.py)"));
        dirty = false;
        Autosave();
        UpdateChangeLabel();
        return true;
    }

    void EditChangeList()
    {
        using var dlg = new ChangeListDialog(changes);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        changes = dlg.Result;
        ChangesEdited();
        if (engineError != null)
            MessageBox.Show(this, engineError, "Problem in the change list", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        else ShowSkipped("Some lines are skipped");
    }

    void MainForm_FormClosing(object sender, FormClosingEventArgs e)
    {
        if (!ConfirmDiscard()) e.Cancel = true;
    }

    // ================================================================= apply / restore

    void UpdateModsLabel()
    {
        if (mods?.StateError != null)
        {
            lblMods.Text = "⚠ Backup problem – Apply/Restore blocked (click Apply for details)";
            lblMods.ForeColor = Color.Firebrick;
        }
        else if (mods?.ModsActive == true)
        {
            var p = mods.Current.Profile;
            lblMods.Text = $"● Mods active ({mods.Current.Bundles.Count} files{(string.IsNullOrEmpty(p) ? "" : ", " + p)})";
            lblMods.ForeColor = Color.DarkOrange;
        }
        else
        {
            lblMods.Text = "Original game files";
            lblMods.ForeColor = Color.SeaGreen;
        }
        btnRestore.Enabled = mods?.ModsActive == true;
    }

    async Task ApplyAsync()
    {
        if (originals == null || mods == null) return;
        if (engineError != null)
        {
            MessageBox.Show(this, "The change list has an error – fix it first (Profile → Edit change list):\n\n" + engineError,
                "Cannot apply", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (DumpIO.ReadGameVersion(settings.GameFolder) != dataVersion)
        {
            MessageBox.Show(this, "The game was updated since the data was read. Please rescan first (Game → Rescan).",
                "Game updated", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (engine.Modified.Count == 0)
        {
            if (mods.ModsActive && MessageBox.Show(this, "The change list is empty. Restore the original game files?", "Nothing to apply",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                await RestoreAsync(false);
            return;
        }
        var msg = $"Write {changes.Count} change line(s) into {engine.Bundles.Count()} game file(s)?\n\n" +
                  (engine.Warnings.Count > 0 ? $"⚠ {engine.Warnings.Count} line(s) are skipped (see Profile → Preview changes).\n\n" : "") +
                  "• Close Dawn of War IV first.\n• The originals are backed up and can be restored at any time.\n" +
                  "• Use modded files for skirmish/campaign only – restore before playing online.";
        if (MessageBox.Show(this, msg, "Apply changes", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;

        SetBusy(true);
        var prog = new Progress<string>(SetStatus);
        try
        {
            var res = engine;
            var name = profilePath != null ? Path.GetFileNameWithoutExtension(profilePath) : "untitled";
            var log = await Task.Run(() => mods.Apply(res, dataVersion, name, prog));
            SetStatus($"Applied – {engine.Bundles.Count()} file(s) written.");
            var lines = new List<string> { "Changes:" };
            lines.AddRange(engine.Log);
            lines.Add("");
            lines.Add("Files:");
            lines.AddRange(log);
            using var dlg = new LogDialog("Changes applied", lines);
            dlg.ShowDialog(this);
        }
        catch (Exception e)
        {
            MessageBox.Show(this, "Applying failed:\n\n" + e.Message + "\n\nUse 'Restore originals' if the game behaves oddly.",
                "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            SetStatus("Apply failed.");
        }
        finally
        {
            SetBusy(false);
            UpdateModsLabel();
        }
    }

    async Task RestoreAsync(bool ask = true)
    {
        if (mods == null || !mods.ModsActive) return;
        if (ask && MessageBox.Show(this, "Put all original game files back?\n(Your change list stays in the editor.)", "Restore originals",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        SetBusy(true);
        try
        {
            var log = await Task.Run(() => mods.RestoreAll(new Progress<string>(SetStatus)));
            SetStatus("Original files restored.");
            using var dlg = new LogDialog("Originals restored", log);
            dlg.ShowDialog(this);
        }
        catch (Exception e)
        {
            MessageBox.Show(this, "Restoring failed:\n\n" + e.Message + "\n\nAs a fallback use Steam → Properties → Installed Files → Verify integrity of game files.",
                "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            SetBusy(false);
            UpdateModsLabel();
        }
    }

    // ================================================================= lists

    Faction P => prev != null && currentKey != null ? prev.GetValueOrDefault(currentKey) : null;
    Faction O => orig != null && currentKey != null ? orig.GetValueOrDefault(currentKey) : null;

    void SelectFaction(string key)
    {
        if (orig == null || (key != "all" && !orig.ContainsKey(key))) return;
        currentKey = key;
        selected = null;
        foreach (Button b in factionPanel.Controls)
        {
            b.FlatAppearance.BorderSize = (string)b.Tag == key ? 4 : 1;
            b.FlatAppearance.BorderColor = (string)b.Tag == key ? Color.Gold : b.BackColor;
        }
        foreach (var lv in new[] { lvUnits, lvBuildings, lvResearch, lvUpgrades }) lv.SelectedItems.Clear();
        FillLists();
        ShowFactionOverview();
    }

    bool Match(string text) =>
        string.IsNullOrWhiteSpace(txtFilter.Text) || text.Contains(txtFilter.Text.Trim(), StringComparison.OrdinalIgnoreCase);

    bool UnitChanged(Unit u)
    {
        if (changedNames.Contains(u.Id)) return true;
        if (u.Squad.Any(m => changedNames.Contains(m.Id ?? "") || m.Weapons.Any(w => changedNames.Contains(w.Id)))) return true;
        if (u.Veterancy != null && changedNames.Contains(u.Veterancy.Id)) return true;
        if (u.Wargear.Any(g => changedNames.Contains(g.Id))) return true;
        var o = O?.Units.GetValueOrDefault(u.Id);
        if (o != null)
            for (int i = 0; i < Math.Min(o.Build.Count, u.Build.Count); i++)
                if (o.Build[i].Cost.ToString() != u.Build[i].Cost.ToString() || o.Build[i].Time.V != u.Build[i].Time.V) return true;
        return false;
    }

    static string Mark(bool changed, string text) => changed ? "● " + text : text;

    void FillLists()
    {
        var f = P;
        if (f == null)
        {
            // "All factions": only the faction-wide overview, no lists
            foreach (var lv in new[] { lvUnits, lvBuildings, lvResearch, lvUpgrades }) lv.Items.Clear();
            foreach (TabPage p in tabs.TabPages) p.Text = p.Text.Split(' ')[0];
            return;
        }
        Fill(lvUnits, f.Units.Values
            .Where(u => chkVariants.Checked || u.Playable)
            .Where(u => Match(u.DisplayName + " " + u.Id))
            .OrderBy(u => Array.IndexOf(UnitCategories, u.Category)).ThenBy(u => u.DisplayName),
            u => new[] { Mark(UnitChanged(u), u.DisplayName), u.Variant, u.Build.FirstOrDefault()?.Cost?.ToString() ?? "", SquadSummary(u) }, u => u,
            u => u.Category);

        Fill(lvBuildings, f.Buildings.Values
            .Where(b => chkVariants.Checked || b.Units.Count + b.Research.Count + b.Upgrades.Count > 0 || b.Cost != null)
            .Where(b => Match(b.DisplayName + " " + b.Id)).OrderBy(b => b.Id),
            b => new[] { Mark(changedNames.Contains(b.Id) || (b.Cost != null && changedNames.Contains(b.Cost.Obj)), $"{b.DisplayName}  ({Short(b.Id)})"),
                         b.Cost?.ToString() ?? "", b.Health?.ToString() ?? "" }, b => b);

        Fill(lvResearch, f.Research.Values
            .Where(r => chkVariants.Checked || r.OfferedBy.Count > 0)
            .Where(r => Match(r.DisplayName + " " + r.Id)).OrderBy(r => r.DisplayName),
            r => new[] { Mark(changedNames.Contains(r.Id), r.DisplayName), r.Cost.ToString(), r.Time.ToString(), string.Join(", ", r.OfferedBy.Select(Short)) }, r => r);

        Fill(lvUpgrades, f.Upgrades.Values
            .Where(u => Match(u.Name + " " + u.Id)).OrderBy(u => u.Slot).ThenBy(u => u.Name),
            u => new[] { Mark(changedNames.Contains(u.Id), string.IsNullOrEmpty(u.Name) ? u.Id : u.Name), u.Cost.ToString(), u.Time.ToString(), u.Slot ?? "" }, u => u);

        foreach (TabPage p in tabs.TabPages)
        {
            var lv = (ListView)p.Controls[0];
            p.Text = p.Text.Split(' ')[0] + $" ({lv.Items.Count})";
        }
    }

    static readonly string[] UnitCategories = { "infantry", "vehicles", "heroes" };
    static readonly Dictionary<string, string> CategoryTitles = new() { ["infantry"] = "Infantry", ["vehicles"] = "Vehicles and walkers", ["heroes"] = "Heroes" };

    static void Fill<T>(ListView lv, IEnumerable<T> items, Func<T, string[]> cols, Func<T, object> tag, Func<T, string> group = null)
    {
        // keep the selection across refreshes
        string selId = lv.SelectedItems.Count > 0 ? IdOf(lv.SelectedItems[0].Tag) : null;
        lv.BeginUpdate();
        lv.Items.Clear();
        lv.Groups.Clear();
        lv.ShowGroups = group != null;
        foreach (var it in items)
        {
            var c = cols(it);
            var li = new ListViewItem(c[0]) { Tag = tag(it) };
            if (group != null)
            {
                var g = group(it) ?? "";
                li.Group = lv.Groups[g] ?? lv.Groups.Add(g, CategoryTitles.GetValueOrDefault(g, g));
            }
            for (int i = 1; i < c.Length; i++) li.SubItems.Add(c[i]);
            if (c[0].StartsWith("● ")) li.ForeColor = Color.DarkOrange;
            lv.Items.Add(li);
            if (selId != null && IdOf(li.Tag) == selId) li.Selected = true;
        }
        lv.EndUpdate();
    }

    static string IdOf(object o) => o switch
    {
        Unit u => u.Id, Building b => b.Id, Research r => r.Id, Upgrade g => g.Id, _ => null,
    };

    static string SquadSummary(Unit u) =>
        string.Join(" + ", u.Squad.Where(m => m.Amount > 0).Select(m => m.Amount.ToString()));

    static string Short(string id) => id == null ? "" : string.Join("_", id.Split('_').Skip(2));

    // ================================================================= detail grid

    void ShowSelected(ListView lv)
    {
        if (lv.SelectedItems.Count == 0) return;
        selected = lv.SelectedItems[0].Tag;
        RefreshDetail();
    }

    void RefreshDetail()
    {
        if (P == null) { if (currentKey == "all") ShowFactionOverview(); return; }
        if (selected == null) { ShowFactionOverview(); return; }
        // re-resolve the selected entity in the current preview
        var id = IdOf(selected);
        switch (selected)
        {
            case Unit: if (P.Units.TryGetValue(id, out var u)) { selected = u; ShowUnit(u, O.Units[id]); } break;
            case Building: if (P.Buildings.TryGetValue(id, out var b)) { selected = b; ShowBuilding(b, O.Buildings[id]); } break;
            case Research: if (P.Research.TryGetValue(id, out var r)) { selected = r; ShowResearch(r, O.Research[id]); } break;
            case Upgrade:
                var g = P.Upgrades.GetValueOrDefault(id);
                if (g != null) { selected = g; ShowUpgrade(g, O.Upgrades[id]); }
                break;
        }
    }

    sealed class GridBuilder
    {
        readonly DataGridView g;
        readonly int firstVisible;
        public GridBuilder(DataGridView g)
        {
            this.g = g;
            firstVisible = g.FirstDisplayedScrollingRowIndex;
            g.SuspendLayout();
            g.Rows.Clear();
        }

        public void Group(string title)
        {
            int i = g.Rows.Add(title, "", "", "");
            var row = g.Rows[i];
            row.ReadOnly = true;
            row.DefaultCellStyle.BackColor = GroupBack;
            row.DefaultCellStyle.Font = new Font(g.Font, FontStyle.Bold);
        }

        public void Info(string prop, string value, string note = "")
        {
            int i = g.Rows.Add(prop, value ?? "-", "", note ?? "");
            g.Rows[i].ReadOnly = true;
            g.Rows[i].Cells[1].Style.ForeColor = SystemColors.GrayText;
        }

        public void Edit(string prop, EditSpec s, string note = "")
        {
            if (s == null) return;
            int i = g.Rows.Add(prop, s.Display(s.Current), s.Changed ? s.Display(s.Original) : "", note ?? "");
            var row = g.Rows[i];
            row.Tag = s;
            row.ReadOnly = false;
            row.Cells[0].ReadOnly = row.Cells[2].ReadOnly = row.Cells[3].ReadOnly = true;
            if (s.Changed)
            {
                row.Cells[1].Style.BackColor = ChangedBack;
                row.Cells[1].Style.Font = new Font(g.Font, FontStyle.Bold);
            }
        }

        public void Done()
        {
            g.ResumeLayout();
            if (firstVisible > 0 && firstVisible < g.Rows.Count) g.FirstDisplayedScrollingRowIndex = firstVisible;
        }
    }

    // ---------- spec helpers (original value from 'o', current from 'p')

    static EditSpec Spec(string target, string field, Val o, Val p, bool integer = false, double scale = 1, string suffix = "")
    {
        if (o?.V == null) return null;
        return new EditSpec
        {
            Target = target, Field = field, Original = o.V.Value, Current = p?.V ?? o.V.Value,
            Integer = integer, Scale = scale, Suffix = suffix,
        };
    }

    static void CostRows(GridBuilder d, string label, string target, CostVal o, CostVal p, string note = "")
    {
        if (o == null) return;
        if (o.V.Count == 0) { d.Info(label, "free", note); return; }
        foreach (var (key, val) in o.V)
        {
            if (double.IsNaN(val)) continue;
            var cur = p?.V.GetValueOrDefault(key, val) ?? val;
            d.Edit($"{label} ({Res.Label(key)})", new EditSpec { Target = target, Field = key, Original = val, Current = cur, Integer = true }, note);
        }
    }

    void ShowUnit(Unit u, Unit o)
    {
        lblTitle.Text = u.DisplayName;
        lblId.Text = u.Id;
        var d = new GridBuilder(grid);
        var addable = new List<(VetEffects.Effect Eff, EditSpec Spec)>();

        d.Group("Unit");
        for (int i = 0; i < u.Squad.Count && i < o.Squad.Count; i++)
        {
            var m = u.Squad[i]; var om = o.Squad[i];
            d.Edit($"Squad: {Short(m.Id)}", new EditSpec
            {
                Target = u.Id, Field = m.AmountPath, Original = om.Amount, Current = m.Amount, Integer = true,
            }, m.Kind == "vehicle" ? "vehicles in the squad" : "models of this type");
        }
        d.Edit("Armor", Spec(u.Id, "armor", o.Armor, u.Armor, true), Note(o.Armor));
        d.Edit("Invulnerable save", Spec(u.Id, "invuln", o.Invuln, u.Invuln, false, 100, "%"), Note(o.Invuln));
        d.Edit("Ranged combat range", Spec(u.Id, "range", o.Range, u.Range));
        d.Edit("Vision range", Spec(u.Id, "vision", o.Vision, u.Vision));
        d.Edit("Upkeep", Spec(u.Id, "upkeep", o.Upkeep, u.Upkeep));
        d.Edit("Forced retreat time", Spec(u.Id, "retreat_time", o.RetreatTime, u.RetreatTime), Note(o.RetreatTime));
        d.Edit("Noosphere level required", Spec(u.Id, "noosphere_level", o.NoosphereLevel, u.NoosphereLevel, true));
        if (o.ReinforceAbility != null)
        {
            var shared = "shared ability " + o.ReinforceAbility + " – changes affect every unit using it";
            d.Edit("Reinforcement: seconds per model", Spec(o.ReinforceAbility, "spawn_interval", o.ReinforceInterval, u.ReinforceInterval), shared);
            if (o.ReinforceCost?.V is > 0)
                d.Edit("Reinforcement: cost (share of model cost)", Spec(o.ReinforceAbility, "reinforce_cost", o.ReinforceCost, u.ReinforceCost, false, 100, "%"), shared);
            if (o.ReinforceInterval == null && o.ReinforceAid?.V is > 0)
                d.Edit("Field repair amount", Spec(o.ReinforceAbility, "aid", o.ReinforceAid, u.ReinforceAid), shared);
        }

        d.Group("Build");
        if (o.Build.Count == 0) d.Info("Built in", "-", "not produced by a building (summoned, hero or test unit)");
        else
        {
            var where = string.Join(", ", o.Build.Select(b => Short(b.Building)));
            var note = o.Build.Count > 1 ? "applies to all: " + where : "in " + where;
            CostRows(d, "Cost", "build:" + u.Id, o.Build[0].Cost, u.Build.FirstOrDefault()?.Cost, note);
            d.Edit("Build time (s)", Spec("build:" + u.Id, "time", o.Build[0].Time, u.Build.FirstOrDefault()?.Time), note);
        }

        for (int i = 0; i < u.Squad.Count && i < o.Squad.Count; i++)
        {
            var m = u.Squad[i]; var om = o.Squad[i];
            d.Group($"{m.Amount}× {m.Id ?? "(unresolved)"}");
            if (m.Missing || om.Missing) { d.Info("Data", "-", "not found in scan"); continue; }
            d.Edit("Health (per model)", Spec(m.Id, "health", om.Health, m.Health, true), Note(om.Health));
            if (om.ArmourOfContempt != null)
                d.Edit("Armour of Contempt", Spec(m.Id, "aoc", om.ArmourOfContempt, m.ArmourOfContempt, true), Note(om.ArmourOfContempt));
            d.Edit("Speed", Spec(m.Id, "speed", om.Speed, m.Speed));
            for (int w = 0; w < m.Weapons.Count && w < om.Weapons.Count; w++)
            {
                var pw = m.Weapons[w]; var ow = om.Weapons[w];
                var label = (ow.Melee ? "Melee " : "") + Short(ow.Id);
                if (ow.Blast?.V is > 0)
                    d.Edit($"{label}: blast damage", Spec(ow.Id, "blast", ow.Blast, pw.Blast), $"radius {Val.Fmt(ow.BlastRadius ?? 0)}");
                else
                    d.Edit($"{label}: damage{(ow.PerMinute ? " /min" : "")}", Spec(ow.Id, "damage", ow.Damage, pw.Damage), Note(ow.Damage));
                d.Edit($"{label}: armor penetration", Spec(ow.Id, "ap", ow.Ap, pw.Ap, true), Note(ow.Ap));
            }
        }

        if (u.Veterancy != null && o.Veterancy != null)
        {
            d.Group("Veterancy – " + o.Veterancy.Id + (o.VeterancyCampaign != null ? "  (skirmish file)" : ""));
            d.Edit("Number of levels", new EditSpec
            {
                Target = o.Veterancy.Id, Field = "levels", Original = o.Veterancy.Xp.Count, Current = u.Veterancy.Xp.Count, Integer = true,
            }, "levels above 10 work in game (level icon stays blank); new levels continue the last step");
            {
                var spec = new EditSpec { Target = o.Veterancy.Id, Field = "levels_xp", Original = 0, Current = 0 };
                var ex = changes.LastOrDefault(c => c.Key == spec.Key);
                if (ex != null) { try { spec.Current = ChangeEngine.Calc(1, ex.Value); } catch (ChangeException) { } }
                d.Edit("XP factor for extra levels", spec, "0 = continue the last XP step; e.g. 1.2 = each extra level needs 20 % more XP than the one before");
            }
            {
                var spec = new EditSpec { Target = o.Veterancy.Id, Field = "models_per_level", Original = 0, Current = 0, Integer = true };
                var ex = changes.LastOrDefault(c => c.Key == spec.Key);
                if (ex != null) { try { spec.Current = Math.Round(ChangeEngine.Calc(0, ex.Value)); } catch (ChangeException) { } }
                d.Edit("Extra models per level-up", spec, "models are added on every level-up (spawn immediately, reinforce like normal); 0 = off");
            }
            for (int i = 0; i < o.Veterancy.Xp.Count && i < u.Veterancy.Xp.Count; i++)
                d.Edit($"XP for level {i + 1}", new EditSpec
                {
                    Target = o.Veterancy.Id, Field = $"RequiredExperiencePerLevel[{i}].ExperiencePoints",
                    Original = o.Veterancy.Xp[i], Current = u.Veterancy.Xp[i], Integer = true,
                });
            foreach (var ob in o.Veterancy.Buffs)
            {
                var pb = u.Veterancy.Buffs.FirstOrDefault(b => b.Name == ob.Name);
                d.Edit($"{ob.Name} bonus per level", VetSpec(o.Veterancy.Id, ob.Name + "/level", ob.Absolute, ob.PerLevel[0], pb?.PerLevel[0] ?? ob.PerLevel[0]),
                    "level n gets n × this · at level 10: " + VetFmt((pb ?? ob).PerLevel.LastOrDefault(), ob.Absolute));
            }
            // effects that are not in the original file: added by the profile, or available to add
            foreach (var eff in VetEffects.All)
            {
                if (o.Veterancy.Buffs.Any(b => b.Class == eff.Class)) continue;
                var pb = u.Veterancy.Buffs.FirstOrDefault(b => b.Class == eff.Class);
                bool abs = eff.Modifier == "AbsoluteModifier";
                var spec = VetSpec(o.Veterancy.Id, "+" + eff.Key + "/level", abs, 0, pb?.PerLevel[0] ?? 0);
                if (pb != null)
                    d.Edit($"+ {eff.Key} per level (new)", spec, eff.Label + " · at level 10: " + VetFmt(pb.PerLevel.LastOrDefault(), abs));
                else
                    addable.Add((eff, spec));
            }
            if (o.VeterancyCampaign != null)
                d.Info("Campaign file", o.VeterancyCampaign.Id, "used in the campaign; edit via the change list");
        }

        if (o.Wargear.Count > 0)
        {
            d.Group("Wargear / squad upgrades");
            foreach (var og in o.Wargear)
            {
                var pg = u.Wargear.FirstOrDefault(x => x.Id == og.Id) ?? og;
                var label = string.IsNullOrEmpty(og.Name) ? og.Id : og.Name;
                CostRows(d, label, og.Id, og.Cost, pg.Cost, string.Join(", ", og.Effects) + (og.Preinstalled ? " · pre-installed" : ""));
                d.Edit($"{label}: time (s)", Spec(og.Id, "time", og.Time, pg.Time), Note(og.Time));
            }
        }
        if (addable.Count > 0)
        {
            d.Group("Add veterancy effect – enter a value per level (0 = none)");
            foreach (var (eff, spec) in addable)
                d.Edit($"+ {eff.Key} per level", spec, eff.Label);
        }
        d.Done();
    }

    static EditSpec VetSpec(string target, string field, bool absolute, double original, double current) => absolute
        ? new EditSpec { Target = target, Field = field, Original = original, Current = current }
        : new EditSpec { Target = target, Field = field, Original = original, Current = current, Scale = 100, Suffix = "%", PercentSpec = true };

    static string VetFmt(double x, bool absolute) => absolute ? "+" + Val.Fmt(x) : Pct(x);

    void ShowBuilding(Building b, Building o)
    {
        lblTitle.Text = b.DisplayName;
        lblId.Text = b.Id;
        var d = new GridBuilder(grid);
        d.Group("Building");
        if (o.Cost != null) CostRows(d, "Construction cost", o.Cost.Obj, o.Cost, b.Cost, o.Cost.Obj);
        d.Edit("Health", Spec(b.Id, "health", o.Health, b.Health, true), Note(o.Health));
        if (o.Armor.HasValue)
            d.Edit("Armor", new EditSpec { Target = b.Id, Field = "armor", Original = o.Armor.Value, Current = b.Armor ?? o.Armor.Value, Integer = true });
        if (b.Units.Count > 0)
        {
            d.Group("Produces (edit costs on the unit)");
            foreach (var uid in b.Units)
            {
                var u = P.Units.GetValueOrDefault(uid);
                var opt = u?.Build.FirstOrDefault(x => x.Building == b.Id);
                d.Info(u?.DisplayName ?? uid, opt?.Cost?.ToString() ?? "", opt != null ? $"{opt.Time}s" : "");
            }
        }
        if (b.Research.Count > 0)
        {
            d.Group("Research (edit on the Research tab)");
            foreach (var rid in b.Research)
            {
                var r = P.Research.GetValueOrDefault(rid);
                d.Info(r?.DisplayName ?? rid, r?.Cost?.ToString() ?? "", r != null ? $"{r.Time}s" : "");
            }
        }
        if (b.Upgrades.Count > 0)
        {
            d.Group("Building upgrades (edit on the Upgrades tab)");
            foreach (var gid in b.Upgrades)
            {
                var g = P.Upgrades.GetValueOrDefault(gid);
                d.Info(string.IsNullOrEmpty(g?.Name) ? gid : g.Name, g?.Cost?.ToString() ?? "", g != null ? $"{g.Time}s" : "");
            }
        }
        d.Done();
    }

    void ShowResearch(Research r, Research o)
    {
        lblTitle.Text = r.DisplayName;
        lblId.Text = r.Id;
        var d = new GridBuilder(grid);
        d.Group("Research");
        CostRows(d, "Cost", r.Id, o.Cost, r.Cost);
        d.Edit("Research time (s)", Spec(r.Id, "time", o.Time, r.Time));
        d.Edit("Noosphere level required", Spec(r.Id, "noosphere_level", o.NoosphereLevel, r.NoosphereLevel, true));
        d.Info("Requires research", o.Requires ?? "-");
        d.Info("Offered by", o.OfferedBy.Count == 0 ? "-" : string.Join(", ", o.OfferedBy),
            o.OfferedBy.Count == 0 ? "not offered by any building (likely unused)" : "");
        d.Info("Effects", string.Join(", ", o.Effects));
        d.Done();
    }

    void ShowUpgrade(Upgrade g, Upgrade o)
    {
        lblTitle.Text = string.IsNullOrEmpty(g.Name) ? g.Id : g.Name;
        lblId.Text = g.Id;
        var d = new GridBuilder(grid);
        d.Group("Upgrade");
        d.Info("Slot", o.Slot ?? "-");
        CostRows(d, "Cost", g.Id, o.Cost, g.Cost);
        d.Edit("Upgrade time (s)", Spec(g.Id, "time", o.Time, g.Time), Note(o.Time));
        d.Info("Effects", string.Join(", ", o.Effects));
        d.Info("Offered by building", o.OfferedBy.Count == 0 ? "-" : string.Join(", ", o.OfferedBy),
            o.OfferedBy.Count == 0 ? "unit wargear (bought on the squad)" : "");
        var users = P.Units.Values.Where(u => u.Playable && u.Wargear.Any(w => w.Id == g.Id)).Select(u => u.DisplayName).ToList();
        if (users.Count > 0) d.Info("Used by", string.Join(", ", users));
        d.Done();
    }

    static readonly Dictionary<string, string> GroupTitles = new()
    {
        ["infantry"] = "Infantry (all models, their weapons and squads)",
        ["vehicles"] = "Vehicles and walkers",
        ["heroes"] = "Heroes (mounted or not)",
        ["buildings"] = "Buildings",
        ["general"] = "Research and veterancy",
    };

    /// <summary>Faction-wide changes: one percentage per group and value, applied to every variant
    /// relative to its own current value (skirmish and campaign values keep their difference).</summary>
    void ShowFactionOverview()
    {
        if (currentKey == null || groupIndex == null) return;
        var facName = currentKey == "all" ? "All factions" : Linker.FactionList.First(f => f.Key == currentKey).Name;
        lblTitle.Text = facName + " – faction-wide changes";
        lblId.Text = "Enter a percentage (e.g. 10 or -15). Applies to all variants – skirmish, campaign, Last Stand – relative to each value.";
        var d = new GridBuilder(grid);
        foreach (var cat in ChangeEngine.GroupCategories)
        {
            d.Group(GroupTitles[cat]);
            foreach (var (field, label) in ChangeEngine.GroupFields[cat])
            {
                var target = $"group:{currentKey}:{cat}";
                int count;
                try { count = ChangeEngine.ExpandGroup(groupIndex, target, field).Count; }
                catch (ChangeException) { count = 0; }
                if (count == 0) continue;
                var spec = new EditSpec { Target = target, Field = field, Original = 0, GroupPercent = true };
                var existing = changes.LastOrDefault(c => c.Key == spec.Key);
                if (existing != null)
                {
                    try { spec.Current = ChangeEngine.Calc(1, existing.Value) - 1; }
                    catch (ChangeException) { }
                }
                d.Edit(label, spec, $"{count} entries" + (existing != null && !existing.Value.StartsWith("x") ? $" · rule: {existing.Value}" : ""));
            }
            if (cat is "infantry" or "vehicles" or "heroes")
            {
                var target = $"group:{currentKey}:{cat}";
                List<RawObject> vets;
                try { vets = ChangeEngine.ExpandGroup(groupIndex, target, "+DMG/level").Select(t => t.Obj).ToList(); }
                catch (ChangeException) { vets = new(); }
                if (vets.Count == 0) continue;
                d.Group($"{GroupTitles[cat]} – veterancy effects ({vets.Count} veterancy files)");
                {
                    var lv = vets.Select(o => J.Arr(o.Data["RequiredExperiencePerLevel"]).Count()).GroupBy(x => x).OrderByDescending(g => g.Count()).ToList();
                    var spec = new EditSpec { Target = target, Field = "levels", Original = lv[0].Key, Current = lv[0].Key, Integer = true };
                    var ex = changes.LastOrDefault(c => c.Key == spec.Key);
                    if (ex != null) { try { spec.Current = Math.Round(ChangeEngine.Calc(lv[0].Key, ex.Value)); } catch (ChangeException) { } }
                    d.Edit("Number of levels", spec, "vanilla: " + string.Join(", ", lv.Select(g => $"{g.Count()}× {g.Key}")) + " · level icon above 10 stays blank");
                    var xs = new EditSpec { Target = target, Field = "levels_xp", Original = 0, Current = 0 };
                    var xe = changes.LastOrDefault(c => c.Key == xs.Key);
                    if (xe != null) { try { xs.Current = ChangeEngine.Calc(1, xe.Value); } catch (ChangeException) { } }
                    d.Edit("XP factor for extra levels", xs, "0 = continue the last XP step; e.g. 1.2 = each extra level needs 20 % more XP than the one before");
                    var ms = new EditSpec { Target = target, Field = "models_per_level", Original = 0, Current = 0, Integer = true };
                    var me = changes.LastOrDefault(c => c.Key == ms.Key);
                    if (me != null) { try { ms.Current = Math.Round(ChangeEngine.Calc(0, me.Value)); } catch (ChangeException) { } }
                    d.Edit("Extra models per level-up", ms, "models are added on every level-up (spawn immediately, reinforce like normal); 0 = off");
                }
                foreach (var eff in VetEffects.All)
                {
                    // vanilla values of all files of this group
                    var vals = vets.Select(o => VetEffects.FirstLevel(o.Data, eff)).ToList();
                    var dist = vals.GroupBy(v => v).OrderByDescending(g => g.Count()).ToList();
                    if (!eff.Common && dist.All(g => g.Key == 0)) continue;
                    double vanilla = dist[0].Key;
                    var field = "+" + eff.Key + "/level";
                    var spec = VetSpec(target, field, eff.Absolute, vanilla, vanilla);
                    var existing = changes.LastOrDefault(c => c.Key == spec.Key);
                    if (existing != null)
                    {
                        try { spec.Current = VetEffects.PerLevel(existing.Value, 1)[0]; }
                        catch (ChangeException) { }
                    }
                    string F(double v) => eff.Absolute ? Val.Fmt(v) : Pct(v);
                    var now = dist.Count == 1
                        ? (vanilla == 0 ? "none have it" : $"all {F(vanilla)}")
                        : string.Join(", ", dist.Select(g => $"{g.Count()}× {(g.Key == 0 ? "none" : F(g.Key))}"));
                    int foreign = vals.Count(v => v == 0) > 0
                        ? vets.Where(o => VetEffects.FirstLevel(o.Data, eff) == 0).Select(o => o.Bundle).Distinct()
                              .Count(b => !VetEffects.BundleKnows(groupIndex.Types, b, eff))
                        : 0;
                    d.Edit($"{eff.Key} per level", spec,
                        $"{eff.Label} · vanilla: {now}" + (foreign > 0 ? " · adding it here is EXPERIMENTAL (new type for this faction)" : ""));
                }
            }
        }
        d.Done();
    }

    static string Note(Val o) => o?.HasOverride == true ? $"base value {Val.Fmt(o.Base.Value)}" : "";

    static string Pct(double x) => (x * 100).ToString("0.#") + "%";

    // ---------- editing

    void Grid_CellEndEdit(object sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex != 1) return;
        var row = grid.Rows[e.RowIndex];
        if (row.Tag is not EditSpec s) return;
        var text = Convert.ToString(row.Cells[1].Value);
        if (!s.TryParse(text, out var raw))
        {
            System.Media.SystemSounds.Beep.Play();
            row.Cells[1].Value = s.Display(s.Current);
            return;
        }
        if (Math.Abs(raw - s.Current) < 1e-9)
        {
            row.Cells[1].Value = s.Display(s.Current);
            return;
        }
        if (Math.Abs(raw - s.Original) < 1e-9)
            changes.RemoveAll(c => c.Key == s.Key);
        else
            UpsertChange(s.ToChange(raw));
        // defer: the grid is rebuilt, which must not happen inside its own event
        BeginInvoke(new Action(ChangesEdited));
    }
}
