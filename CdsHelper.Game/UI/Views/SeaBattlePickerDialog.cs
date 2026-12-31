using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CdsHelper.Game.Local.Helpers;
using CdsHelper.Support.Local.Models;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 커스텀 발견물 · 추가 퀘스트의 「[해전]」 줄을 짓는 창 — 함대(또는 바다 괴물) → 제독 → 배 차례로 고른다(<see cref="SeaTerms"/>).
/// </summary>
/// <remarks>제독을 안 고르면 함대의 제독이고, 배를 안 고르면 함대의 배나 제독 능력으로 저절로 짓는 배다.</remarks>
public sealed class SeaBattlePickerDialog : GameWindow
{
    private readonly Engine.Game _game;
    private readonly IReadOnlyList<Fleet>? _embedded;
    private readonly ListBox _fleets = new() { Width = 270, Margin = new Thickness(0, 4, 10, 0) };
    private readonly ListBox _people = new() { Margin = new Thickness(0, 4, 0, 0) };
    private readonly TextBox _find = new() { Width = 200, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly ComboBox _hull = new() { Width = 130, Margin = new Thickness(0, 0, 6, 0) };
    private readonly TextBlock _shipText = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 };
    private readonly TextBlock _preview = new() { TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _shipRow;
    private readonly DockPanel _admiralSide;
    private readonly List<int> _ships = [];
    private int _admiral = -1;
    private bool _filling;

    /// <summary>지은 줄의 글(「[해전]」 뒤). 안 지었으면 null.</summary>
    public string? Picked { get; private set; }

    /// <summary>왼쪽 목록의 「함대 없이」 줄 — 제독 한 사람으로 짓는다.</summary>
    private const string NoFleet = "";

    private SeaBattlePickerDialog(Engine.Game game, string current, IReadOnlyList<Fleet>? embedded)
    {
        _game = game;
        _embedded = embedded;
        Title = "해전 넣기";
        Width = 860;
        Height = 720;
        Background = Brushes.White;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var left = new DockPanel();
        var fleetHead = new StackPanel { Orientation = Orientation.Horizontal, Children = { Label("1. 상대 함대"), Push("함대 짓기…", EditFleets) } };
        DockPanel.SetDock(fleetHead, Dock.Top);
        left.Children.Add(fleetHead);
        left.Children.Add(_fleets);

        _admiralSide = new DockPanel();
        var findRow = new StackPanel { Orientation = Orientation.Horizontal, Children = { Label("2. 제독 (안 고르면 함대의 제독)  찾기"), _find } };
        DockPanel.SetDock(findRow, Dock.Top);
        _admiralSide.Children.Add(findRow);
        _admiralSide.Children.Add(_people);

        foreach (var row in Hull.Rows) _hull.Items.Add(row.Name);
        _hull.SelectedIndex = 0;
        _shipRow = new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(10, 8, 10, 0),
            Children =
            {
                Label("3. 배"), _hull,
                Push("더하기", () => { if (_ships.Count < Fleet.MaxShips) _ships.Add(_hull.SelectedIndex); Show(); }),
                Push("마지막 빼기", () => { if (_ships.Count > 0) _ships.RemoveAt(_ships.Count - 1); Show(); }),
                Push("비우기", () => { _ships.Clear(); Show(); }),
                _shipText,
            },
        };

        var bar = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(10, 6, 4, 10),
            Children = { Push("넣기", Choose), Push("취소", Close) },
        };
        var preview = new Border
        {
            BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(1), Margin = new Thickness(10, 8, 10, 0), Padding = new Thickness(8), Height = 230,
            Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _preview },
        };

        var page = new DockPanel();
        foreach (var part in new FrameworkElement[] { bar, preview, _shipRow })
        {
            DockPanel.SetDock(part, Dock.Bottom);
            page.Children.Add(part);
        }
        var lists = new DockPanel { Margin = new Thickness(10, 10, 10, 0) };
        DockPanel.SetDock(left, Dock.Left);
        lists.Children.Add(left);
        lists.Children.Add(_admiralSide);
        page.Children.Add(lists);
        Content = page;

        // 지금 줄이 있으면 그 값으로 연다.
        var now = SeaTerms.Parse(current, embedded);
        string who = FleetTable.Base[0].Name;
        if (now.Error == null)
        {
            if (now.Monster) who = UserDiscoveries.Monsters.First(m => m.Person == now.Person).Name;
            else if (now.Fleet is { } fleet) { who = fleet.Name; if (now.AdmiralText.Length > 0) _admiral = now.Person; }
            else { who = NoFleet; _admiral = now.Person; }
            if (now.ShipsText.Length > 0) _ships.AddRange(now.Ships.Select(s => s.HullId));
        }
        FillFleets(who);
        FillPeople();

        _fleets.SelectionChanged += (_, _) => { if (!_filling) Show(); };
        _people.SelectionChanged += (_, _) =>
        {
            if (_filling || _people.SelectedItem is not ListBoxItem { Tag: int id }) return;
            _admiral = id;
            Show();
        };
        _find.TextChanged += (_, _) => FillPeople();
        Show();
    }

    private static TextBlock Label(string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };

    private static Button Push(string text, Action act)
    {
        var button = new Button { Content = text, Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 6, 0) };
        button.Click += (_, _) => act();
        return button;
    }

    private string Who => (_fleets.SelectedItem as ListBoxItem)?.Tag as string ?? NoFleet;

    private void FillFleets(string pick)
    {
        _filling = true;
        _fleets.Items.Clear();
        void Head(string text) => _fleets.Items.Add(new ListBoxItem { Content = text, IsEnabled = false, FontWeight = FontWeights.Bold });
        void Add(string name, string text)
        {
            var item = new ListBoxItem { Content = text, Tag = name };
            _fleets.Items.Add(item);
            if (name == pick) _fleets.SelectedItem = item;
        }
        Head("함대");
        foreach (var f in FleetTable.Base) Add(f.Name, $"{f.Name}  ({FleetView.NationName(_game, f.Nation)})");
        var mine = FleetTable.Mine.Concat((_embedded ?? []).Where(f => FleetTable.FindByName(f.Name) == null)).ToList();
        if (mine.Count > 0) Head("지은 함대");
        foreach (var f in mine) Add(f.Name, f.Name);
        Head("함대 없이");
        Add(NoFleet, "제독 한 사람으로 짓기");
        Head("바다 괴물");
        foreach (var (name, _) in UserDiscoveries.Monsters) Add(name, name);
        _fleets.SelectedItem ??= _fleets.Items[1];
        _fleets.ScrollIntoView(_fleets.SelectedItem);
        _filling = false;
    }

    private void FillPeople()
    {
        _filling = true;
        _people.Items.Clear();
        string want = _find.Text.Trim();
        void Add(int id, string text)
        {
            var item = new ListBoxItem { Content = text, Tag = id };
            _people.Items.Add(item);
            if (id == _admiral) _people.SelectedItem = item;
        }
        Add(-1, "(함대의 제독)");
        foreach (var row in PersonTable.Open().People)
        {
            if (row.Name.Length == 0 || SeaTerms.IsMonster(row.Id)) continue;
            if (want.Length > 0 && !row.Name.Contains(want, StringComparison.OrdinalIgnoreCase) && row.Id.ToString() != want) continue;
            string job = _game.PersonTemplates?.Find(row.Id)?.JobName is { Length: > 0 } j ? $"  [{j}]" : "";
            // 능력은 날값(보이는 값 + 1)이다.
            string might = row.Stats.Length > Ability.Might ? $"  무력 {row.Stats[Ability.Might] - 1}" : "";
            Add(row.Id, $"{row.Id,3}  {row.Name}{job}{might}");
        }
        if (_people.SelectedItem != null) _people.ScrollIntoView(_people.SelectedItem);
        _filling = false;
    }

    private void EditFleets()
    {
        string now = Who;
        string? made = FleetDialog.Show(this, _game, now);
        FillFleets(made ?? now);
        Show();
    }

    /// <summary>지금 고른 것으로 줄의 글을 짓는다. 모자라면 null.</summary>
    private string? Compose()
    {
        string who = Who;
        if (UserDiscoveries.Monsters.Any(m => m.Name == who)) return who;
        // 같은 이름이 둘이면 번호로 적는다.
        string admiral = "";
        if (_admiral >= 0 && PersonTable.Open().Find(_admiral) is { } row)
            admiral = SeaTerms.PersonOf(row.Name) == _admiral ? row.Name : $"{_admiral}";
        if (who == NoFleet) return admiral.Length == 0 ? null : SeaTerms.Write(FleetTable.FindByName(admiral) == null ? admiral : $"{_admiral}", hulls: _ships);
        return SeaTerms.Write(who, admiral, _ships);
    }

    private new void Show()
    {
        bool monster = UserDiscoveries.Monsters.Any(m => m.Name == Who);
        _admiralSide.IsEnabled = _shipRow.IsEnabled = !monster;
        _shipText.Text = _ships.Count == 0 ? "정하지 않음 — 함대의 배 그대로" : string.Join(" · ", _ships.Select(h => Hull.Rows[h].Name));
        if (Compose() is not { } text) { _preview.Text = "제독을 골라 주세요."; return; }
        var t = SeaTerms.Parse(text, _embedded);
        _preview.Text = $"[해전] {text}\n\n" + (t.Error ?? (monster ? "바다 괴물과 싸웁니다. 제독 · 배는 정하지 않습니다."
                                                                    : FleetView.Describe(_game, t.Person, t.Nation, t.Ships)));
    }

    private void Choose()
    {
        if (Compose() is not { } text) { MessageBox.Show(this, "제독을 골라 주세요.", Title); return; }
        if (SeaTerms.Parse(text, _embedded).Error is { } why) { MessageBox.Show(this, why, Title); return; }
        Picked = text;
        Close();
    }

    /// <summary>창을 띄워 해전 줄을 짓는다. 「[해전]」 뒤의 글, 취소했으면 null.</summary>
    public static string? Pick(Window owner, Engine.Game game, string current = "", IReadOnlyList<Fleet>? embedded = null)
    {
        var window = new SeaBattlePickerDialog(game, current, embedded) { Owner = owner };
        window.ShowDialog();
        return window.Picked;
    }
}
