using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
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
    private readonly ListBox _fleets = new() { Width = 310, Margin = new Thickness(0, 4, 10, 0) };
    /// <summary>제독 표의 한 줄. 무력은 보이는 값이다.</summary>
    private sealed record Person(int Id, string Name, string Job, string Nation, int Might);

    private const string AnyJob = "모든 직업";

    private readonly DataGrid _people = new()
    {
        AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, CanUserDeleteRows = false, CanUserReorderColumns = false,
        CanUserResizeRows = false, HeadersVisibility = DataGridHeadersVisibility.Column, SelectionMode = DataGridSelectionMode.Single,
        GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, HorizontalGridLinesBrush = Brushes.Gainsboro, Margin = new Thickness(0, 4, 0, 0),
    };
    private readonly ComboBox _job = new() { Width = 110, Margin = new Thickness(0, 0, 10, 0) };
    private readonly ICollectionView _rows;
    private readonly TextBox _find = new() { Width = 130, Margin = new Thickness(0, 0, 10, 0), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly ComboBox _hull = new() { Width = 130, Margin = new Thickness(0, 0, 6, 0) };
    private readonly TextBlock _shipText = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 };
    private readonly FleetPicture _picture = new() { Margin = new Thickness(0, 0, 0, 8) };
    private readonly TextBlock _preview = new() { TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _shipRow;
    private readonly DockPanel _admiralSide;
    private readonly List<string> _ships = [];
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
        Width = 940;
        Height = 800;
        Background = Brushes.White;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var left = new DockPanel();
        var fleetHead = new StackPanel { Orientation = Orientation.Horizontal, Children = { Label("1. 상대 함대"), Push("함대 만들기…", EditFleets) } };
        DockPanel.SetDock(fleetHead, Dock.Top);
        left.Children.Add(fleetHead);
        left.Children.Add(_fleets);

        _admiralSide = new DockPanel();
        var findRow = new StackPanel { Orientation = Orientation.Horizontal, Children = { Label("2. 제독"), Label("직업"), _job, Label("찾기"), _find, Push("함대의 제독으로", ClearAdmiral) } };
        DockPanel.SetDock(findRow, Dock.Top);
        _admiralSide.Children.Add(findRow);
        _admiralSide.Children.Add(_people);

        var people = SeaTerms.People().Select(row =>
        {
            var t = _game.PersonTemplates?.Find(row.Id);
            // 능력은 날값(보이는 값 + 1)이다.
            return new Person(row.Id, row.Name, t?.JobName ?? "", t?.Nation is { } nation ? FleetView.NationName(_game, nation) : "",
                              row.Stats.Length > Ability.Might ? row.Stats[Ability.Might] - 1 : 0);
        }).ToList();
        _job.Items.Add(AnyJob);
        foreach (string job in people.Select(p => p.Job).Where(j => j.Length > 0).Distinct().Order()) _job.Items.Add(job);
        _job.SelectedIndex = 0;
        void Column(string head, string path, double width) =>
            _people.Columns.Add(new DataGridTextColumn { Header = head, Binding = new Binding(path), Width = new DataGridLength(width), SortMemberPath = path });
        Column("번호", nameof(Person.Id), 50);
        Column("이름", nameof(Person.Name), 190);
        Column("직업", nameof(Person.Job), 75);
        Column("나라", nameof(Person.Nation), 165);
        Column("무력", nameof(Person.Might), 60);
        _rows = new ListCollectionView(people) { Filter = o => o is Person p && Fits(p) };
        _people.ItemsSource = _rows;
        // 무력은 처음 누르면 센 사람부터 — 그 뒤로는 누를 때마다 뒤집힌다.
        _people.Sorting += (_, e) =>
        {
            if (e.Column.SortMemberPath == nameof(Person.Might) && e.Column.SortDirection == null)
                e.Column.SortDirection = ListSortDirection.Ascending;
        };

        foreach (var ship in ShipTable.Base) _hull.Items.Add(ship.Name);
        _hull.SelectedIndex = 0;
        _shipRow = new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(10, 8, 10, 0),
            Children =
            {
                Label("3. 배"), _hull,
                Push("더하기", () => { if (_ships.Count < Fleet.MaxShips) _ships.Add((string)_hull.SelectedItem); Show(); }),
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
            BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(1), Margin = new Thickness(10, 8, 10, 0), Padding = new Thickness(8), Height = 180,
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
        DockPanel.SetDock(_picture, Dock.Top);
        lists.Children.Add(_picture);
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
            if (now.ShipsText.Length > 0) _ships.AddRange(now.Ships.Select(ShipTable.NameOf));
        }
        FillFleets(who);
        PickAdmiral();

        _fleets.SelectionChanged += (_, _) => { if (!_filling) Show(); };
        _people.SelectionChanged += (_, _) =>
        {
            if (_filling || _people.SelectedItem is not Person picked) return;
            _admiral = picked.Id;
            Show();
        };
        _find.TextChanged += (_, _) => Refilter();
        _job.SelectionChanged += (_, _) => Refilter();
        Loaded += (_, _) => PickAdmiral();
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
        void Add(string name, string text, int person = -1)
        {
            var item = new ListBoxItem { Content = person < 0 ? text : FleetPicture.Line(_game, person, text), Tag = name };
            _fleets.Items.Add(item);
            if (name == pick) _fleets.SelectedItem = item;
        }
        Head("함대");
        foreach (var f in FleetTable.Base) Add(f.Name, $"{f.Name}  ({FleetView.NationName(_game, f.Nation)})", f.Admiral);
        var mine = FleetTable.Mine.Concat((_embedded ?? []).Where(f => FleetTable.FindByName(f.Name) == null)).ToList();
        if (mine.Count > 0) Head("내가 만든 함대");
        foreach (var f in mine) Add(f.Name, f.Name, f.Admiral);
        Head("함대 없이");
        Add(NoFleet, "제독만 고르기");
        Head("바다 괴물");
        foreach (var (name, person) in UserDiscoveries.Monsters) Add(name, name, person);
        _fleets.SelectedItem ??= _fleets.Items[1];
        _fleets.ScrollIntoView(_fleets.SelectedItem);
        _filling = false;
    }

    /// <summary>찾기 글과 직업에 맞는 인물인지.</summary>
    private bool Fits(Person p)
    {
        string want = _find.Text.Trim();
        return (_job.SelectedItem is not string job || job == AnyJob || p.Job == job)
               && (want.Length == 0 || p.Name.Contains(want, StringComparison.OrdinalIgnoreCase) || p.Id.ToString() == want);
    }

    /// <summary>거르기를 다시 한다. 고른 제독은 걸러져 안 보여도 그대로다.</summary>
    private void Refilter()
    {
        _filling = true;
        _rows.Refresh();
        _filling = false;
        PickAdmiral();
    }

    /// <summary>고른 제독의 줄을 표에서 짚는다. 안 골랐거나 걸러졌으면 아무 줄도 안 짚는다.</summary>
    private void PickAdmiral()
    {
        _filling = true;
        _people.SelectedItem = _rows.Cast<Person>().FirstOrDefault(p => p.Id == _admiral);
        if (_people.SelectedItem is { } row) _people.ScrollIntoView(row);
        _filling = false;
    }

    /// <summary>고른 제독을 물려 함대의 제독으로 되돌린다.</summary>
    private void ClearAdmiral()
    {
        _admiral = -1;
        PickAdmiral();
        Show();
    }

    private void EditFleets()
    {
        string now = Who;
        string? made = FleetDialog.Create(this, _game, now);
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
        if (who == NoFleet) return admiral.Length == 0 ? null : SeaTerms.Write(FleetTable.FindByName(admiral) == null ? admiral : $"{_admiral}", ships: _ships);
        return SeaTerms.Write(who, admiral, _ships);
    }

    private new void Show()
    {
        bool monster = UserDiscoveries.Monsters.Any(m => m.Name == Who);
        _admiralSide.IsEnabled = _shipRow.IsEnabled = !monster;
        _shipText.Text = _ships.Count == 0 ? "정하지 않음 — 함대의 배 그대로" : string.Join(" · ", _ships);
        if (Compose() is not { } text) { _preview.Text = "제독을 골라 주세요."; _picture.Clear(); return; }
        var t = SeaTerms.Parse(text, _embedded);
        if (t.Error == null) _picture.Show(_game, t.Person, t.Nation, t.Ships);
        else _picture.Clear();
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

    /// <summary>화면 밖 시험 — 직업을 고르고 무력 머리글을 그 횟수만큼 누른 뒤 앞 다섯 줄을 준다.</summary>
    internal string SortForTest(string job, int clicks)
    {
        _job.SelectedItem = job;
        UpdateLayout();
        static IEnumerable<DependencyObject> Under(DependencyObject at) =>
            Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(at)).Select(i => VisualTreeHelper.GetChild(at, i)).SelectMany(c => Under(c).Prepend(c));
        var head = Under(_people).OfType<System.Windows.Controls.Primitives.DataGridColumnHeader>().First(h => h.Content as string == "무력");
        for (int i = 0; i < clicks; i++)
            typeof(System.Windows.Controls.Primitives.ButtonBase).GetMethod("OnClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(head, null);
        return string.Join(" · ", _rows.Cast<Person>().Take(5).Select(p => $"{p.Name} {p.Job} {p.Might}"));
    }

    /// <summary>창을 띄워 해전 줄을 짓는다. 「[해전]」 뒤의 글, 취소했으면 null.</summary>
    public static string? Pick(Window owner, Engine.Game game, string current = "", IReadOnlyList<Fleet>? embedded = null)
    {
        var window = new SeaBattlePickerDialog(game, current, embedded) { Owner = owner };
        window.ShowDialog();
        return window.Picked;
    }
}
