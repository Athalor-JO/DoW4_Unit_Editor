using DoW4UnitEditor.Core;

namespace DoW4UnitEditor.UI;

/// <summary>Phase 2: read-only browser for factions, units, buildings, research and upgrades.</summary>
public sealed class MainForm : Form
{
    readonly AppSettings settings = AppSettings.Load();
    GameData data;
    Faction current;

    // top
    readonly TextBox txtFolder = new() { ReadOnly = true, Dock = DockStyle.Fill };
    readonly Button btnBrowse = new() { Text = "Browse…", AutoSize = true };
    readonly Button btnRescan = new() { Text = "Rescan", AutoSize = true, Enabled = false };
    readonly Label lblVersion = new() { AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(8, 6, 0, 0) };

    // left
    readonly FlowLayoutPanel factionPanel = new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(6) };

    // middle
    readonly TabControl tabs = new() { Dock = DockStyle.Fill };
    readonly TextBox txtFilter = new() { Dock = DockStyle.Top, PlaceholderText = "Filter…" };
    readonly CheckBox chkVariants = new() { Text = "Show all variants (campaign, Last Stand, templates)", Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(4) };
    readonly ListView lvUnits = MakeList("Unit", "Variant", "Cost", "Squad");
    readonly ListView lvBuildings = MakeList("Building", "Cost", "Health");
    readonly ListView lvResearch = MakeList("Research", "Cost", "Time", "Where");
    readonly ListView lvUpgrades = MakeList("Upgrade", "Cost", "Time", "Slot");

    // right
    readonly Label lblTitle = new() { Dock = DockStyle.Top, Font = new Font("Segoe UI", 13f, FontStyle.Bold), Height = 32, Padding = new Padding(4, 4, 0, 0) };
    readonly Label lblId = new() { Dock = DockStyle.Top, ForeColor = SystemColors.GrayText, Height = 20, Padding = new Padding(6, 0, 0, 0) };
    readonly ListView lvDetail = new()
    {
        Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable,
        ShowGroups = true, GridLines = false,
    };

    // bottom
    readonly StatusStrip status = new();
    readonly ToolStripStatusLabel lblStatus = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    readonly ToolStripProgressBar progress = new() { Visible = false, Width = 220 };

    static readonly (string key, string label, Color color)[] FactionTiles =
    {
        ("spm", "Space Marines", Color.FromArgb(40, 70, 130)),
        ("ork", "Orks", Color.FromArgb(60, 110, 45)),
        ("nec", "Necrons", Color.FromArgb(30, 120, 100)),
        ("adm", "Adeptus Mechanicus", Color.FromArgb(150, 40, 40)),
        ("imp", "Imperial Guard", Color.FromArgb(110, 95, 55)),
    };

    public MainForm()
    {
        Text = "DoW4 Unit Editor (unofficial) – read-only preview";
        Width = 1400; Height = 860;
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 9.5f);

        // ---------- top bar
        var top = new TableLayoutPanel { Dock = DockStyle.Top, Height = 40, ColumnCount = 5, Padding = new Padding(6) };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.Controls.Add(new Label { Text = "Game folder:", AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 6, 0, 0) }, 0, 0);
        top.Controls.Add(txtFolder, 1, 0);
        top.Controls.Add(btnBrowse, 2, 0);
        top.Controls.Add(btnRescan, 3, 0);
        top.Controls.Add(lblVersion, 4, 0);
        btnBrowse.Click += (_, _) => BrowseFolder();
        btnRescan.Click += (_, _) => _ = ScanAsync();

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

        // ---------- detail
        lvDetail.Columns.Add("Property", 220);
        lvDetail.Columns.Add("Value (skirmish)", 230);
        lvDetail.Columns.Add("Note", 260);
        var right = new Panel { Dock = DockStyle.Fill };
        right.Controls.Add(lvDetail);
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
        status.Items.Add(progress);

        Controls.Add(split);
        Controls.Add(leftHost);
        Controls.Add(top);
        Controls.Add(footer);
        Controls.Add(status);

        Shown += async (_, _) => await StartupAsync();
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

    // ================================================================= loading

    async Task StartupAsync()
    {
        if (!AppSettings.LooksLikeGameFolder(settings.GameFolder))
        {
            SetStatus("Choose your Dawn of War IV folder (the one containing version.txt).");
            return;
        }
        txtFolder.Text = settings.GameFolder;
        btnRescan.Enabled = true;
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
            MessageBox.Show(this, "The game was updated since the last scan. The data will be read again.",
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
        btnRescan.Enabled = true;
        _ = ScanAsync();
    }

    async Task ScanAsync()
    {
        var folder = settings.GameFolder;
        if (!AppSettings.LooksLikeGameFolder(folder)) return;
        btnBrowse.Enabled = btnRescan.Enabled = false;
        progress.Visible = true;
        var prog = new Progress<(int done, int total, string current)>(p =>
        {
            progress.Maximum = Math.Max(1, p.total);
            progress.Value = Math.Min(p.done, progress.Maximum);
            SetStatus($"Reading bundles {p.done}/{p.total}  {p.current}");
        });
        try
        {
            var version = DumpIO.ReadGameVersion(folder);
            var result = await Task.Run(() => new Scanner().Scan(folder, prog, CancellationToken.None));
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
            progress.Visible = false;
            btnBrowse.Enabled = btnRescan.Enabled = true;
        }
    }

    async Task UseDataAsync(string version, List<RawObject> objs)
    {
        SetStatus("Linking data…");
        var factions = await Task.Run(() => Linker.Link(objs));
        data = new GameData { GameVersion = version, Objects = objs, Factions = factions };
        lblVersion.Text = "Game " + (version?.Split('\n').LastOrDefault() ?? "?");
        foreach (Button b in factionPanel.Controls) b.Enabled = true;
        int units = factions.Values.Sum(f => f.Units.Values.Count(u => u.Playable));
        SetStatus($"{objs.Count} data objects loaded – {units} playable units. Pick a faction.");
        SelectFaction(current?.Key ?? "spm");
    }

    // ================================================================= lists

    void SelectFaction(string key)
    {
        if (data == null || !data.Factions.TryGetValue(key, out current)) return;
        foreach (Button b in factionPanel.Controls)
            b.FlatAppearance.BorderSize = (string)b.Tag == key ? 4 : 1;
        foreach (Button b in factionPanel.Controls)
            b.FlatAppearance.BorderColor = (string)b.Tag == key ? Color.Gold : b.BackColor;
        FillLists();
    }

    bool Match(string text) =>
        string.IsNullOrWhiteSpace(txtFilter.Text) || text.Contains(txtFilter.Text.Trim(), StringComparison.OrdinalIgnoreCase);

    void FillLists()
    {
        if (current == null) return;
        Fill(lvUnits, current.Units.Values
            .Where(u => chkVariants.Checked || u.Playable)
            .Where(u => Match(u.DisplayName + " " + u.Id))
            .OrderBy(u => u.DisplayName),
            u => new[] { u.DisplayName, u.Variant, u.Build.FirstOrDefault()?.Cost?.ToString() ?? "", SquadSummary(u) }, u => u);

        Fill(lvBuildings, current.Buildings.Values
            .Where(b => chkVariants.Checked || b.Units.Count + b.Research.Count + b.Upgrades.Count > 0 || b.Cost != null)
            .Where(b => Match(b.DisplayName + " " + b.Id)).OrderBy(b => b.Id),
            b => new[] { $"{b.DisplayName}  ({Short(b.Id)})", b.Cost?.ToString() ?? "", b.Health?.ToString() ?? "" }, b => b);

        Fill(lvResearch, current.Research.Values
            .Where(r => chkVariants.Checked || r.OfferedBy.Count > 0)
            .Where(r => Match(r.DisplayName + " " + r.Id)).OrderBy(r => r.DisplayName),
            r => new[] { r.DisplayName, r.Cost.ToString(), r.Time.ToString(), string.Join(", ", r.OfferedBy.Select(Short)) }, r => r);

        Fill(lvUpgrades, current.Upgrades.Values
            .Where(u => Match(u.Name + " " + u.Id)).OrderBy(u => u.Slot).ThenBy(u => u.Name),
            u => new[] { string.IsNullOrEmpty(u.Name) ? u.Id : u.Name, u.Cost.ToString(), u.Time.ToString(), u.Slot ?? "" }, u => u);

        foreach (TabPage p in tabs.TabPages)
        {
            var lv = (ListView)p.Controls[0];
            p.Text = p.Text.Split(' ')[0] + $" ({lv.Items.Count})";
        }
    }

    static void Fill<T>(ListView lv, IEnumerable<T> items, Func<T, string[]> cols, Func<T, object> tag)
    {
        lv.BeginUpdate();
        lv.Items.Clear();
        foreach (var it in items)
        {
            var c = cols(it);
            var li = new ListViewItem(c[0]) { Tag = tag(it) };
            for (int i = 1; i < c.Length; i++) li.SubItems.Add(c[i]);
            lv.Items.Add(li);
        }
        lv.EndUpdate();
    }

    static string SquadSummary(Unit u) =>
        string.Join(" + ", u.Squad.Where(m => m.Amount > 0).Select(m => m.Amount.ToString()));

    static string Short(string id) => id == null ? "" : string.Join("_", id.Split('_').Skip(2));

    // ================================================================= detail

    void ShowSelected(ListView lv)
    {
        if (lv.SelectedItems.Count == 0) return;
        switch (lv.SelectedItems[0].Tag)
        {
            case Unit u: ShowUnit(u); break;
            case Building b: ShowBuilding(b); break;
            case Research r: ShowResearch(r); break;
            case Upgrade g: ShowUpgrade(g); break;
        }
    }

    sealed class DetailBuilder
    {
        readonly ListView lv;
        ListViewGroup group;
        public DetailBuilder(ListView lv) { this.lv = lv; lv.BeginUpdate(); lv.Items.Clear(); lv.Groups.Clear(); }
        public void Group(string name) { group = new ListViewGroup(name); lv.Groups.Add(group); }
        public void Row(string prop, string value, string note = "")
        {
            var li = new ListViewItem(prop, group);
            li.SubItems.Add(value ?? "-");
            li.SubItems.Add(note ?? "");
            lv.Items.Add(li);
        }
        public void Row(string prop, Val v, string extra = "")
        {
            if (v == null) return;
            var note = v.HasOverride ? $"base {Val.Fmt(v.Base.Value)} (skirmish override)" : "";
            if (!string.IsNullOrEmpty(extra)) note = string.IsNullOrEmpty(note) ? extra : note + " · " + extra;
            Row(prop, v.ToString(), note);
        }
        public void Row(string prop, CostVal c)
        {
            if (c == null) return;
            Row(prop, c.ToString(), c.HasOverride ? "base " + new CostVal { V = c.Base }.ToString() + " (skirmish override)" : "");
        }
        public void Done() => lv.EndUpdate();
    }

    void Title(string title, string id)
    {
        lblTitle.Text = title;
        lblId.Text = id;
    }

    void ShowUnit(Unit u)
    {
        Title(u.DisplayName, u.Id);
        var d = new DetailBuilder(lvDetail);

        d.Group("Unit");
        d.Row("Squad", SquadSummary(u), string.Join(", ", u.Squad.Select(m => $"{m.Amount}× {Short(m.Id)}")));
        d.Row("Armor", u.Armor);
        d.Row("Invulnerable save", u.Invuln);
        d.Row("Ranged combat range", u.Range);
        d.Row("Vision range", u.Vision);
        d.Row("Upkeep", u.Upkeep);
        d.Row("Forced retreat time", u.RetreatTime);
        d.Row("Noosphere level required", u.NoosphereLevel);

        d.Group("Build");
        if (u.Build.Count == 0) d.Row("Built in", "-", "not produced by a building (summoned, hero or test unit)");
        foreach (var b in u.Build)
        {
            d.Row("Cost – " + Short(b.Building), b.Cost);
            d.Row("Build time – " + Short(b.Building), b.Time, "seconds");
        }

        foreach (var m in u.Squad)
        {
            d.Group($"{m.Amount}× {m.Id ?? "(unresolved)"}");
            if (m.Missing) { d.Row("Data", "-", "not found in scan"); continue; }
            d.Row("Health (per model)", m.Health);
            d.Row("Armour of Contempt", m.ArmourOfContempt);
            d.Row("Speed", m.Speed);
            foreach (var w in m.Weapons)
            {
                var label = (w.Melee ? "Melee: " : "Weapon: ") + Short(w.Id);
                if (w.Blast?.V is > 0)
                    d.Row(label, $"{w.Blast} blast", $"radius {Val.Fmt(w.BlastRadius ?? 0)} · AP {w.Ap}");
                else
                    d.Row(label, $"{w.Damage}{(w.PerMinute ? " /min" : "")}",
                        $"AP {w.Ap}" + (w.Damage.HasOverride ? $" · base {Val.Fmt(w.Damage.Base.Value)}" : "")
                        + (w.MaxRange?.V is > 0 ? $" · max range {w.MaxRange}" : ""));
            }
        }

        if (u.Veterancy != null)
        {
            d.Group("Veterancy – " + u.Veterancy.Id);
            d.Row("XP per level", string.Join(" / ", u.Veterancy.Xp), $"total {u.Veterancy.Xp.Sum()}");
            foreach (var b in u.Veterancy.Buffs)
                d.Row(b.Name + " per level", string.Join(" / ", b.PerLevel.Select(Pct)), "level 1 … 10");
            if (u.VeterancyCampaign != null)
                d.Row("Campaign file", u.VeterancyCampaign.Id, "XP " + string.Join("/", u.VeterancyCampaign.Xp.Take(3)) + "…");
        }

        if (u.Wargear.Count > 0)
        {
            d.Group("Wargear / squad upgrades");
            foreach (var g in u.Wargear)
                d.Row(string.IsNullOrEmpty(g.Name) ? g.Id : g.Name,
                    g.Cost.V.Count == 0 ? "free" : g.Cost.ToString(),
                    $"{g.Time}s · {string.Join(", ", g.Effects)}" + (g.Preinstalled ? " · pre-installed" : ""));
        }
        d.Done();
    }

    void ShowBuilding(Building b)
    {
        Title(b.DisplayName, b.Id);
        var d = new DetailBuilder(lvDetail);
        d.Group("Building");
        d.Row("Construction cost", b.Cost);
        d.Row("Health", b.Health);
        d.Row("Armor", b.Armor.HasValue ? Val.Fmt(b.Armor.Value) : "-");
        if (b.Units.Count > 0)
        {
            d.Group("Produces");
            foreach (var uid in b.Units)
            {
                var u = current.Units.GetValueOrDefault(uid);
                var opt = u?.Build.FirstOrDefault(o => o.Building == b.Id);
                d.Row(u?.DisplayName ?? uid, opt?.Cost?.ToString() ?? "", opt != null ? $"{opt.Time}s" : "");
            }
        }
        if (b.Research.Count > 0)
        {
            d.Group("Research");
            foreach (var rid in b.Research)
            {
                var r = current.Research.GetValueOrDefault(rid);
                d.Row(r?.DisplayName ?? rid, r?.Cost?.ToString() ?? "", r != null ? $"{r.Time}s" : "");
            }
        }
        if (b.Upgrades.Count > 0)
        {
            d.Group("Building upgrades");
            foreach (var gid in b.Upgrades)
            {
                var g = current.Upgrades.GetValueOrDefault(gid);
                d.Row(string.IsNullOrEmpty(g?.Name) ? gid : g.Name, g?.Cost?.ToString() ?? "", g != null ? $"{g.Time}s" : "");
            }
        }
        d.Done();
    }

    void ShowResearch(Research r)
    {
        Title(r.DisplayName, r.Id);
        var d = new DetailBuilder(lvDetail);
        d.Group("Research");
        d.Row("Cost", r.Cost);
        d.Row("Research time", r.Time, "seconds");
        d.Row("Noosphere level required", r.NoosphereLevel);
        d.Row("Requires research", r.Requires ?? "-");
        d.Row("Offered by", r.OfferedBy.Count == 0 ? "-" : string.Join(", ", r.OfferedBy),
            r.OfferedBy.Count == 0 ? "not offered by any building (likely unused)" : "");
        d.Row("Effects", string.Join(", ", r.Effects));
        d.Done();
    }

    void ShowUpgrade(Upgrade g)
    {
        Title(string.IsNullOrEmpty(g.Name) ? g.Id : g.Name, g.Id);
        var d = new DetailBuilder(lvDetail);
        d.Group("Upgrade");
        d.Row("Slot", g.Slot ?? "-");
        d.Row("Cost", g.Cost);
        d.Row("Upgrade time", g.Time, "seconds");
        d.Row("Effects", string.Join(", ", g.Effects));
        d.Row("Offered by building", g.OfferedBy.Count == 0 ? "-" : string.Join(", ", g.OfferedBy),
            g.OfferedBy.Count == 0 ? "unit wargear (bought on the squad)" : "");
        var users = current.Units.Values.Where(u => u.Playable && u.Wargear.Any(w => w.Id == g.Id)).Select(u => u.DisplayName).ToList();
        if (users.Count > 0) d.Row("Used by", string.Join(", ", users));
        d.Done();
    }

    static string Pct(double x) => (x * 100).ToString("0.#") + "%";
}
