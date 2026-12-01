using DoW4UnitEditor.Core;

namespace DoW4UnitEditor.UI;

/// <summary>Text editor for the whole change list (supports wildcards and relative values).</summary>
public sealed class ChangeListDialog : Form
{
    readonly TextBox txt = new()
    {
        Multiline = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.Fill,
        Font = new Font("Consolas", 10f), AcceptsReturn = true, AcceptsTab = true,
    };
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public List<Change> Result { get; private set; }

    static readonly string Help =
        "One change per line:  <target>  <field>  =  <value>      (# starts a comment)\r\n" +
        "Values: 15 (set)   x1.5 (multiply)   +20 / -20 (add)   10% (= 0.10)      Wildcards: unit_ork_*_default\r\n" +
        "unit_: squad armor invuln range vision upkeep retreat_time | md_/vehicle_: health speed aoc | wpn_: damage blast ap\r\n" +
        "vet_: xp, <Buff>/level (e.g. DMG/level = 10%) | res_: cost time startlevel noosphere_level | upg_: cost time | bdg_: health armor\r\n" +
        "build <unit> cost|req|power|waaagh|dominion|time = …   (cost of a unit in every building that builds it)\r\n" +
        "group:<faction|all>:infantry|vehicles|heroes|buildings|general <field> = x1.1   (faction-wide, all variants – see faction overview)\r\n" +
        "abi_*_reinforcement*: spawn_interval (s per model) reinforce_cost (0.75 = 75 %) aid   |  vet_x levels = 12  levels_xp = 1.2  models_per_level = 1\r\n" +
        "Vet effects: vet_x +DMG/level = 5%  (add/set)   vet_x -DMG/level = 0  (remove)   list: = 0,0,1,1,1,2,2,2,3,3\r\n" +
        "  effects: " + string.Join(" ", VetEffects.All.Select(e => e.Key)) + "   · also group:<faction>:infantry +DMG/level = 5%";

    public ChangeListDialog(IEnumerable<Change> changes)
    {
        Text = "Change list";
        Width = 1100; Height = 640;
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Segoe UI", 9.5f);
        txt.Text = ChangeList.Write(changes);

        var help = new Label { Text = Help, Dock = DockStyle.Top, Height = 116, Padding = new Padding(8), ForeColor = SystemColors.GrayText };
        var ok = new Button { Text = "OK", Width = 100 };
        var cancel = new Button { Text = "Cancel", Width = 100, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 44, Padding = new Padding(6) };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        ok.Click += (_, _) =>
        {
            try
            {
                Result = ChangeList.Parse(txt.Text, "list");
                DialogResult = DialogResult.OK;
            }
            catch (ChangeException ex)
            {
                MessageBox.Show(this, ex.Message, "Invalid line", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        CancelButton = cancel;
        Controls.Add(txt);
        Controls.Add(help);
        Controls.Add(buttons);
    }
}

/// <summary>Simple read-only text window (apply / restore logs).</summary>
public sealed class LogDialog : Form
{
    public LogDialog(string title, IEnumerable<string> lines)
    {
        Text = title;
        Width = 900; Height = 520;
        StartPosition = FormStartPosition.CenterParent;
        var txt = new TextBox
        {
            Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.Fill,
            Font = new Font("Consolas", 9.5f), Text = string.Join(Environment.NewLine, lines),
        };
        var close = new Button { Text = "Close", Dock = DockStyle.Bottom, Height = 34, DialogResult = DialogResult.OK };
        Controls.Add(txt);
        Controls.Add(close);
        AcceptButton = close;
    }
}
