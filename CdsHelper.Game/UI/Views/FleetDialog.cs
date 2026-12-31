using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using CdsHelper.Game.Engine.Sea;
using CdsHelper.Game.Local.Helpers;
using CdsHelper.Support.Local.Models;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 함대 창 — 함대마다 제독과 배를 보고, 내 함대를 짓고 고친다(<see cref="FleetTable"/>).
/// </summary>
/// <remarks>앱에 실린 함대는 보기만 한다 — 「복제」로 내 함대를 만들어 고친다. 배는 선체를 고르고 바꿀 칸만 적는다(<see cref="FleetShip"/>).</remarks>
public sealed class FleetDialog : GameWindow
{
    private const int Auto = -2;

    /// <summary>골라 쓰는 칸의 한 줄 — 번호와 이름.</summary>
    public sealed record Pick(int Id, string Name);

    /// <summary>배 표 한 줄. 빈 글 · <see cref="Auto"/> 는 저절로다.</summary>
    private sealed class Row
    {
        public int Hull { get; set; }
        public string Hp { get; set; } = "";
        public string Speed { get; set; } = "";
        public string Capacity { get; set; } = "";
        public int Main { get; set; } = Auto;
        public int Fore { get; set; } = Auto;
        public int Stern { get; set; } = Auto;
        public int Gun { get; set; } = Auto;
        public string Guns { get; set; } = "";
        public string Crew { get; set; } = "";
        public int Figurehead { get; set; } = Auto;

        public static Row Of(FleetShip s) => new()
        {
            Hull = Math.Max(0, s.HullId), Hp = $"{s.Hp}", Speed = $"{s.Speed}", Capacity = $"{s.Capacity}",
            Main = s.Sails?.ElementAtOrDefault(0) ?? Auto, Fore = s.Sails?.ElementAtOrDefault(1) ?? Auto, Stern = s.Sails?.ElementAtOrDefault(2) ?? Auto,
            Gun = s.Gun ?? Auto, Guns = $"{s.Guns}", Crew = $"{s.Crew}", Figurehead = s.Figurehead ?? Auto,
        };

        /// <summary>배로 되돌린다. 수가 아닌 칸이 있으면 null.</summary>
        public FleetShip? ToShip()
        {
            bool bad = false;
            int? Number(string text)
            {
                if (string.IsNullOrWhiteSpace(text)) return null;
                if (int.TryParse(text.Trim(), out int v) && v >= 0) return v;
                bad = true;
                return null;
            }
            var stock = Support.Local.Models.Hull.Table[Hull].Sails;
            int[]? sails = Main == Auto && Fore == Auto && Stern == Auto ? null
                : [.. new[] { Main, Fore, Stern }.Select((v, i) => v == Auto ? stock[i] : v)];
            var ship = new FleetShip(Support.Local.Models.Hull.Rows[Hull].Key, Number(Hp), Number(Speed), Number(Capacity), sails,
                                     Gun == Auto ? null : Gun, Number(Guns), Number(Crew), Figurehead == Auto ? null : Figurehead);
            return bad ? null : ship;
        }
    }

    private readonly Engine.Game _game;
    private readonly ListBox _list = new() { Width = 200, Margin = new Thickness(10, 10, 4, 4) };
    private readonly TextBox _name = new() { Width = 200, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBox _admiral = new() { Width = 200, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBox _note = new() { Width = 520, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly ComboBox _nation = new() { Width = 200, DisplayMemberPath = nameof(Pick.Name), SelectedValuePath = nameof(Pick.Id) };
    private readonly TextBlock _preview = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _status = new() { Margin = new Thickness(10, 4, 10, 8), TextWrapping = TextWrapping.Wrap };
    private readonly DataGrid _grid = new()
    {
        AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false, CanUserSortColumns = false,
        HeadersVisibility = DataGridHeadersVisibility.Column, SelectionMode = DataGridSelectionMode.Single, Margin = new Thickness(0, 6, 0, 0),
    };
    private readonly Button _save, _delete, _addShip, _dropShip;

    private Fleet? _fleet;
    private List<Row> _rows = [];
    private bool _filling;
    private string? _saved;

    private FleetDialog(Engine.Game game, string? start)
    {
        _game = game;
        Title = "함대";
        Width = 1180;
        Height = 760;
        Background = Brushes.White;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _nation.ItemsSource = new List<Pick> { new(-1, "제독의 나라") }
            .Concat((game.Nations?.Nations ?? []).Where(n => n.Name.Length > 0).Select(n => new Pick(n.Id, n.Name))).ToList();

        List<Pick> sails = [new(Auto, "기본"), .. Ship.SailNames.Select((n, i) => new Pick(i, n))];
        _grid.Columns.Add(Combo("선체", nameof(Row.Hull), [.. Hull.Rows.Select(r => new Pick(r.Id, r.Name))], 100));
        _grid.Columns.Add(Text("내구", nameof(Row.Hp), 55));
        _grid.Columns.Add(Text("추진력", nameof(Row.Speed), 55));
        _grid.Columns.Add(Text("용량", nameof(Row.Capacity), 55));
        _grid.Columns.Add(Combo(Ship.MastNames[0], nameof(Row.Main), sails, 85));
        _grid.Columns.Add(Combo(Ship.MastNames[1], nameof(Row.Fore), sails, 85));
        _grid.Columns.Add(Combo(Ship.MastNames[2], nameof(Row.Stern), sails, 85));
        _grid.Columns.Add(Combo("대포", nameof(Row.Gun), [new(Auto, "자동"), new(-1, "없음"), .. Cannon.All.Select((c, i) => new Pick(i, c.Name))], 105));
        _grid.Columns.Add(Text("문수", nameof(Row.Guns), 50));
        _grid.Columns.Add(Text("승원", nameof(Row.Crew), 50));
        _grid.Columns.Add(Combo("선수상", nameof(Row.Figurehead),
            [new(Auto, "없음"), .. Enumerable.Range(0, Ship.FigureheadCount).Select(i => new Pick(i, Figureheads.ShortName(i)))], 120));

        _addShip = Push("배 더하기", () =>
        {
            Commit();
            if (_rows.Count >= Fleet.MaxShips) { _status.Text = $"배는 {Fleet.MaxShips}척까지입니다."; return; }
            _rows.Add(new Row { Hull = _rows.LastOrDefault()?.Hull ?? Hull.Caravel });
            Rebind();
        });
        _dropShip = Push("배 빼기", () =>
        {
            Commit();
            if (_grid.SelectedItem is not Row row) { _status.Text = "뺄 배를 골라 주세요."; return; }
            _rows.Remove(row);
            Rebind();
        });
        _save = Push("저장", Save);
        _delete = Push("지우기", Delete);

        StackPanel Line(params UIElement[] parts)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            foreach (var part in parts) line.Children.Add(part);
            return line;
        }
        var head = new StackPanel
        {
            Children =
            {
                Line(Label("이름"), _name, Label("   제독"), _admiral, Label(" 인물 이름이나 번호")),
                Line(Label("나라"), _nation, Label(" 배를 저절로 지을 때 선체와 대포를 고르는 나라입니다")),
                Line(Label("풀이"), _note),
                Line(_addShip, _dropShip, Label("첫 줄이 기함입니다. 배가 없으면 제독 능력과 연도로 저절로 짓고, 빈칸 · 「자동」 · 「기본」도 저절로 정합니다. 개조 한계를 넘는 값은 잘립니다.")),
            },
        };
        var preview = new Border
        {
            BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(1), Padding = new Thickness(8), Height = 230, Margin = new Thickness(0, 8, 0, 0),
            Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _preview },
        };
        var body = new DockPanel { Margin = new Thickness(6, 6, 10, 4) };
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(preview, Dock.Bottom);
        body.Children.Add(head);
        body.Children.Add(preview);
        body.Children.Add(_grid);

        var bar = new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(10, 4, 10, 0),
            Children = { Push("새 함대", New), Push("복제", Duplicate), _save, _delete, Push("닫기", Close) },
        };
        var page = new DockPanel();
        DockPanel.SetDock(_status, Dock.Bottom);
        DockPanel.SetDock(bar, Dock.Bottom);
        DockPanel.SetDock(_list, Dock.Left);
        page.Children.Add(_status);
        page.Children.Add(bar);
        page.Children.Add(_list);
        page.Children.Add(body);
        Content = page;

        _list.SelectionChanged += (_, _) =>
        {
            if (_filling || _list.SelectedItem is not ListBoxItem { Tag: Fleet picked } || picked.Key == _fleet?.Key) return;
            if (!MayLeave()) { Fill(_fleet!.Key); return; }
            Load(picked);
        };
        _grid.CellEditEnding += (_, _) => Dispatcher.BeginInvoke(ShowPreview, System.Windows.Threading.DispatcherPriority.Background);
        _name.TextChanged += (_, _) => ShowPreview();
        _admiral.LostFocus += (_, _) => ShowPreview();
        _nation.SelectionChanged += (_, _) => ShowPreview();
        Closing += (_, e) => e.Cancel = !MayLeave();

        var first = (start == null ? null : FleetTable.FindByName(start)) ?? FleetTable.Base[0];
        Fill(first.Key);
        Load(first);
        if (FleetTable.Mine.Count == 0 && FleetTable.Broken is { } broken) _status.Text = $"내 함대 파일을 읽지 못했습니다 — {broken}";
    }

    private static TextBlock Label(string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };

    private static Button Push(string text, Action act)
    {
        var button = new Button { Content = text, Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, 6, 0) };
        button.Click += (_, _) => act();
        return button;
    }

    private static DataGridComboBoxColumn Combo(string header, string path, List<Pick> items, double width) => new()
    {
        Header = header, ItemsSource = items, SelectedValuePath = nameof(Pick.Id), DisplayMemberPath = nameof(Pick.Name),
        SelectedValueBinding = new Binding(path) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged },
        Width = new DataGridLength(width),
    };

    private static DataGridTextColumn Text(string header, string path, double width) => new()
    {
        Header = header, Binding = new Binding(path) { Mode = BindingMode.TwoWay }, Width = new DataGridLength(width),
    };

    private void Commit() => _grid.CommitEdit(DataGridEditingUnit.Row, true);

    private bool Mine => _fleet != null && !FleetTable.IsBase(_fleet);

    private void Fill(string pick)
    {
        _filling = true;
        _list.Items.Clear();
        foreach (var f in FleetTable.All)
        {
            var item = new ListBoxItem { Content = FleetTable.IsBase(f) ? f.Name : $"● {f.Name}", Tag = f };
            _list.Items.Add(item);
            if (f.Key == pick) _list.SelectedItem = item;
        }
        _filling = false;
    }

    private void Load(Fleet fleet)
    {
        _filling = true;
        _fleet = fleet;
        _name.Text = fleet.Name;
        _admiral.Text = AdmiralText(fleet.Admiral);
        _nation.SelectedValue = fleet.Nation;
        _note.Text = fleet.Note ?? "";
        _rows = [.. (fleet.Ships ?? []).Select(Row.Of)];
        _name.IsReadOnly = _admiral.IsReadOnly = _note.IsReadOnly = _grid.IsReadOnly = !Mine;
        _nation.IsEnabled = _save.IsEnabled = _delete.IsEnabled = _addShip.IsEnabled = _dropShip.IsEnabled = Mine;
        _filling = false;
        _status.Text = Mine ? "" : "앱에 실린 함대라 보기만 합니다 — 「복제」로 내 함대를 만들어 고칠 수 있습니다.";
        Rebind();
    }

    /// <summary>제독 칸의 글 — 같은 이름이 둘이면 번호로 적는다.</summary>
    private static string AdmiralText(int id) =>
        PersonTable.Open().Find(id)?.Name is { Length: > 0 } name && SeaTerms.PersonOf(name) == id ? name : $"{id}";

    private void Rebind()
    {
        _grid.ItemsSource = null;
        _grid.ItemsSource = _rows;
        ShowPreview();
    }

    /// <summary>칸들을 함대로 거둔다. 어긋났으면 null 이고 까닭을 준다.</summary>
    private Fleet? Collect(out string why)
    {
        why = "";
        if (_fleet is not { } now) { why = "함대를 골라 주세요."; return null; }
        int admiral = SeaTerms.PersonOf(_admiral.Text.Trim());
        if (admiral < 0 || SeaTerms.IsMonster(admiral)) { why = $"제독 「{_admiral.Text.Trim()}」 — 그런 인물이 없습니다."; return null; }
        var ships = _rows.Select(r => r.ToShip()).ToList();
        if (ships.Contains(null)) { why = $"{ships.IndexOf(null) + 1}번째 배에 숫자가 아닌 칸이 있습니다."; return null; }
        return now with
        {
            Name = _name.Text.Trim(), Admiral = admiral, Nation = _nation.SelectedValue is int nation ? nation : -1,
            Ships = [.. ships.OfType<FleetShip>()], Note = _note.Text.Trim(),
        };
    }

    private void ShowPreview()
    {
        if (_filling) return;
        _preview.Text = Collect(out string why) is { } fleet ? FleetView.Describe(_game, fleet.Admiral, fleet.Nation, fleet.Ships) : why;
    }

    /// <summary>고친 것이 있으면 버려도 되는지 묻는다.</summary>
    private bool MayLeave()
    {
        Commit();
        if (!Mine) return true;
        // 배 목록은 참조로 견주므로 글로 바꿔 견준다.
        static string Of(Fleet f) => System.Text.Json.JsonSerializer.Serialize(f with { Ships = f.Ships ?? [], Note = f.Note ?? "" });
        if (Collect(out _) is { } fleet && Of(fleet) == Of(_fleet!)) return true;
        return MessageBox.Show(this, "저장하지 않은 고침이 있습니다. 버릴까요?", Title, MessageBoxButton.YesNo) == MessageBoxResult.Yes;
    }

    private void New() => Add(new Fleet(Guid.NewGuid().ToString(), FreeName("새 함대"), Encounter.PirateLeader), "새 함대를 지었습니다");

    private void Duplicate()
    {
        if (_fleet is not { } source) return;
        Add(source with { Key = Guid.NewGuid().ToString(), Name = FreeName($"{source.Name} 복사본") }, $"「{source.Name}」 을 복제했습니다");
    }

    private void Add(Fleet fleet, string said)
    {
        if (!MayLeave()) return;
        if (FleetTable.Save(fleet) is { } why) { _status.Text = $"짓지 못했습니다 — {why}"; return; }
        _saved = fleet.Name;
        Fill(fleet.Key);
        Load(fleet);
        _status.Text = $"{said} — 칸을 고친 뒤 「저장」을 눌러 주세요.";
    }

    private static string FreeName(string name)
    {
        string free = name;
        for (int n = 2; FleetTable.FindByName(free) != null; n++) free = $"{name} {n}";
        return free;
    }

    private void Save()
    {
        Commit();
        if (Collect(out string why) is not { } fleet) { _status.Text = why; return; }
        if (FleetTable.Save(fleet) is { } trouble) { _status.Text = $"적지 못했습니다 — {trouble}"; return; }
        _saved = fleet.Name;
        Fill(fleet.Key);
        Load(fleet);
        _status.Text = $"「{fleet.Name}」 을 적었습니다. 이 함대를 쓰는 발견물 · 퀘스트는 다시 저장해야 고친 내용이 담깁니다.";
    }

    private void Delete()
    {
        if (!Mine || _fleet is not { } fleet) return;
        if (MessageBox.Show(this, $"「{fleet.Name}」 을 지울까요? 이미 저장한 발견물 · 퀘스트에는 그대로 남습니다.", Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        if (FleetTable.Delete(fleet.Key) is { } why) { _status.Text = $"지우지 못했습니다 — {why}"; return; }
        if (_saved == fleet.Name) _saved = null;
        Fill(FleetTable.Base[0].Key);
        Load(FleetTable.Base[0]);
        _status.Text = $"「{fleet.Name}」 을 지웠습니다.";
    }

    /// <summary>창을 띄운다. 이번에 마지막으로 적은 함대 이름, 없으면 null.</summary>
    /// <param name="start">처음 펼칠 함대 이름.</param>
    public static string? Show(Window owner, Engine.Game game, string? start = null)
    {
        var window = new FleetDialog(game, start) { Owner = owner };
        window.ShowDialog();
        return window._saved;
    }
}
