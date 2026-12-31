using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CdsHelper.Game.Engine.Sea;
using CdsHelper.Game.Local.Helpers;
using CdsHelper.Support.Local.Models;
using CdsHelper.Support.UI.Units;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 선박을 보고 만드는 칸 — 배 한 종류마다 id · 이름 · 값을 정한다(<see cref="ShipTable"/>). 커스텀 발견물 창의 「선박」 탭이다.
/// </summary>
/// <remarks>앱에 실린 선박은 보기만 한다 — 「복제」로 내 선박을 만들어 고친다. 함대는 여기 있는 선박을 id 로 가리킨다.</remarks>
public sealed class ShipPanel : UserControl
{
    /// <summary>선수상이 없음.</summary>
    private const int None = -2;
    private const string Caption = "선박", AnyHull = "모든 선체";

    /// <summary>골라 쓰는 칸의 한 줄 — 번호와 이름.</summary>
    public sealed record Pick(int Id, string Name);

    private readonly Engine.Game _game;
    private readonly CombatArt? _art = CombatArt.Open();
    private readonly ComboBox _filter = new() { Margin = new Thickness(10, 10, 4, 0) };
    private readonly ListBox _list = new() { Width = 220, Margin = new Thickness(10, 6, 4, 4) };
    private readonly TextBox _id = Box(200), _name = Box(200), _note = Box(480);
    private readonly NumericSpinner _hp = Spin(1), _speed = Spin(1), _capacity = Spin(1, 5), _guns = Spin(0), _crew = Spin(1);
    private readonly TextBlock _hpNote = Note(), _speedNote = Note(), _capacityNote = Note(), _gunsNote = Note(), _crewNote = Note();
    private readonly ComboBox _hull = Combo(200), _gun = Combo(200), _figurehead = Combo(200);
    private readonly ComboBox[] _sails = [Combo(110), Combo(110), Combo(110)];
    private readonly Image _picture = new() { Width = 144, Height = 144 };
    private readonly TextBlock _users = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _status = new() { Margin = new Thickness(10, 4, 10, 8), TextWrapping = TextWrapping.Wrap };
    private readonly Button _save, _delete;

    private ShipDesign? _ship;
    private bool _filling;

    public ShipPanel(Engine.Game game)
    {
        _game = game;
        Background = Brushes.White;
        _id.IsReadOnly = true;
        _id.Background = Brushes.WhiteSmoke;

        _filter.Items.Add(AnyHull);
        foreach (var row in Hull.Rows) _filter.Items.Add(row.Name);
        _filter.SelectedIndex = 0;
        _hull.ItemsSource = Hull.Rows.Select(r => new Pick(r.Id, r.Name)).ToList();
        _gun.ItemsSource = new List<Pick> { new(-1, "없음") }.Concat(Cannon.All.Select((c, i) => new Pick(i, c.Name))).ToList();
        _figurehead.ItemsSource = new List<Pick> { new(None, "없음") }
            .Concat(Enumerable.Range(0, Ship.FigureheadCount).Select(i => new Pick(i, Figureheads.ShortName(i)))).ToList();
        foreach (var sail in _sails)
            sail.ItemsSource = Ship.SailNames.Select((n, i) => new Pick(i, n)).ToList();

        _save = Push("저장", Save);
        _delete = Push("지우기", Delete);

        var form = new StackPanel
        {
            Children =
            {
                Line("ID", _id, Note("함대가 이 ID 로 선박을 부릅니다")),
                Line("이름", _name),
                Line("선체", _hull),
                Line("내구", _hp, _hpNote),
                Line("추진력", _speed, _speedNote),
                Line("용량", _capacity, _capacityNote),
                Line("돛", Note(Ship.MastNames[0]), _sails[0], Note(Ship.MastNames[1]), _sails[1], Note(Ship.MastNames[2]), _sails[2]),
                Line("대포", _gun),
                Line("문수", _guns, _gunsNote),
                Line("승원", _crew, _crewNote),
                Line("선수상", _figurehead),
                Line("풀이", _note),
                Line("쓰는 함대", new Border
                {
                    BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(1), Padding = new Thickness(8), Width = 560, Height = 170,
                    Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _users },
                }),
            },
        };
        var body = new DockPanel { Margin = new Thickness(12, 8, 10, 4) };
        var side = new Border
        {
            BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Background = Brushes.AliceBlue, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 6, 0, 0), Child = _picture,
        };
        DockPanel.SetDock(side, Dock.Right);
        body.Children.Add(side);
        body.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = form });

        var bar = new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(10, 4, 10, 0),
            Children = { Push("새 선박", New), Push("복제", Duplicate), _save, _delete },
        };
        var left = new DockPanel();
        DockPanel.SetDock(_filter, Dock.Top);
        left.Children.Add(_filter);
        left.Children.Add(_list);
        var page = new DockPanel();
        DockPanel.SetDock(_status, Dock.Bottom);
        DockPanel.SetDock(bar, Dock.Bottom);
        DockPanel.SetDock(left, Dock.Left);
        page.Children.Add(_status);
        page.Children.Add(bar);
        page.Children.Add(left);
        page.Children.Add(body);
        Content = page;

        _filter.SelectionChanged += (_, _) => { if (!_filling) Fill(_ship?.Id); };
        _list.SelectionChanged += (_, _) =>
        {
            if (_filling || _list.SelectedItem is not ListBoxItem { Tag: ShipDesign picked } || picked.Id == _ship?.Id) return;
            if (!MayLeave()) { Fill(_ship!.Id); return; }
            Load(picked);
        };
        _hull.SelectionChanged += (_, _) => { if (_filling || _hull.SelectedValue is not int id) return; Limit(id); Put(ShipTable.Fill(new FleetShip(Hull.Rows[id].Key, Gun: _gun.SelectedValue as int?))); ShowHull(); };
        Fill(ShipTable.Base[0].Id);
        Load(ShipTable.Base[0]);
        if (ShipTable.Mine.Count == 0 && ShipTable.Broken is { } broken) _status.Text = $"내 선박 파일을 읽지 못했습니다 — {broken}";
    }

    private static TextBox Box(double width) => new() { Width = width, VerticalContentAlignment = VerticalAlignment.Center };

    /// <summary>숫자 칸 — 위값은 선체마다 달라 <see cref="Limit"/> 이 정한다.</summary>
    private static NumericSpinner Spin(int least, int step = 1) => new() { Width = 80, DecimalPlaces = 0, Minimum = least, Step = step };

    private static ComboBox Combo(double width) => new() { Width = width, DisplayMemberPath = nameof(Pick.Name), SelectedValuePath = nameof(Pick.Id) };

    private static TextBlock Note(string text = "") =>
        new() { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0), Foreground = Brushes.DimGray };

    private static StackPanel Line(string head, params UIElement[] parts)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        line.Children.Add(new TextBlock { Text = head, Width = 70, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 0, 0) });
        foreach (var part in parts) line.Children.Add(part);
        return line;
    }

    private static Button Push(string text, Action act)
    {
        var button = new Button { Content = text, Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, 6, 0) };
        button.Click += (_, _) => act();
        return button;
    }

    private bool Mine => _ship != null && !ShipTable.IsBase(_ship);

    private ImageSource? Sprite(int hull) => hull < 0 || _art == null ? null : SeaCombatDialog.Bitmap(_art.Ship(hull, SeaCombatDialog.FrameOf(3)));

    /// <summary>목록을 채운다. 거르기에 걸린 선박만 보이고, 고른 선박이 걸러졌으면 아무 줄도 안 짚는다.</summary>
    private void Fill(string? pick)
    {
        _filling = true;
        _list.Items.Clear();
        int only = _filter.SelectedIndex - 1;
        foreach (var ship in ShipTable.All.Where(s => only < 0 || s.Spec.HullId == only))
        {
            var icon = new Image { Source = Sprite(ship.Spec.HullId), Width = 26, Height = 26, Margin = new Thickness(0, 0, 6, 0) };
            var text = new TextBlock { Text = ShipTable.IsBase(ship) ? ship.Name : $"● {ship.Name}", VerticalAlignment = VerticalAlignment.Center };
            var item = new ListBoxItem { Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, text } }, Tag = ship };
            _list.Items.Add(item);
            if (ship.Id == pick) _list.SelectedItem = item;
        }
        if (_list.SelectedItem is { } picked) _list.ScrollIntoView(picked);
        _filling = false;
    }

    private void Load(ShipDesign ship)
    {
        _filling = true;
        _ship = ship;
        var s = ship.Spec;
        (_id.Text, _name.Text, _note.Text) = (ship.Id, ship.Name, ship.Note ?? "");
        _hull.SelectedValue = s.HullId;
        Limit(s.HullId);
        Put(s);
        _figurehead.SelectedValue = s.Figurehead ?? None;
        bool mine = Mine;
        foreach (var box in new[] { _name, _note }) box.IsReadOnly = !mine;
        foreach (var spin in new[] { _hp, _speed, _capacity, _guns, _crew }) spin.IsEnabled = mine;
        foreach (var box in _sails.Append(_hull).Append(_gun).Append(_figurehead)) box.IsEnabled = mine;
        _save.IsEnabled = _delete.IsEnabled = mine;
        // 한계를 넘게 적어 둔 값은 칸에서 잘린다 — 그것을 고친 것으로 치지 않는다.
        if (mine && Collect() is { } shown) _ship = shown;
        _filling = false;
        _status.Text = mine ? "" : "앱에 실린 선박이라 보기만 합니다 — 「복제」로 내 선박을 만들어 고칠 수 있습니다.";
        ShowHull();
        ShowUsers();
    }

    /// <summary>값 칸을 채운다. 선체를 바꾸면 그 선체의 기본값이 들어간다.</summary>
    private void Put(FleetShip s)
    {
        (_hp.Value, _speed.Value, _capacity.Value, _guns.Value, _crew.Value) = (s.Hp ?? 0, s.Speed ?? 0, s.Capacity ?? 0, s.Guns ?? 0, s.Crew ?? 0);
        for (int i = 0; i < _sails.Length; i++) _sails[i].SelectedValue = s.Sails?.ElementAtOrDefault(i) ?? Ship.NoSail;
        _gun.SelectedValue = s.Gun ?? 0;
    }

    /// <summary>숫자 칸의 위값을 그 선체의 한계로 맞춘다.</summary>
    private void Limit(int hull)
    {
        var spec = Hull.Table[hull];
        var top = new FleetShip(Hull.Rows[hull].Key, Hp: int.MaxValue / 4, Speed: int.MaxValue / 4, Capacity: int.MaxValue / 4).ToShip()!;
        (_hp.Maximum, _speed.Maximum, _capacity.Maximum) = (top.MaxHp, top.MaxSpeed, top.Capacity);
        (_guns.Maximum, _crew.Maximum) = (spec.GunsMax, FleetShip.CrewLimit * spec.Crew);
    }

    /// <summary>고른 선체의 기본값과 한계를 칸 옆에 적고 그림을 바꾼다.</summary>
    private void ShowHull()
    {
        if (_hull.SelectedValue is not int id) return;
        var hull = Hull.FromTable(id);
        var spec = Hull.Table[id];
        var stock = ShipTable.Fill(FleetShip.Of(id));
        _hpNote.Text = $"기본 {spec.Hp} · 한계 {_hp.Maximum}";
        _speedNote.Text = $"기본 {spec.Speed} · 한계 {_speed.Maximum}";
        _capacityNote.Text = $"기본 {spec.Capacity} · 한계 {_capacity.Maximum}";
        _gunsNote.Text = $"기본 {stock.Guns} · 한계 {_guns.Maximum}";
        _crewNote.Text = $"기본 {stock.Crew} · 한계 {_crew.Maximum}";
        for (int i = 0; i < _sails.Length; i++) _sails[i].IsEnabled = Mine && i < hull.MaxMasts;
        _picture.Source = Sprite(id);
    }

    /// <summary>이 선박이 나오는 함대들을 적는다.</summary>
    public void ShowUsers()
    {
        if (_ship is not { } ship) return;
        var lines = new List<string>();
        foreach (var fleet in FleetTable.All)
        {
            if (!fleet.AutoShips)
            {
                int count = fleet.Ships!.Count(s => s.ShipId == ship.Id);
                if (count > 0) lines.Add($"{fleet.Name} — {count}척");
                continue;
            }
            var hits = FleetView.Lineups(_game, fleet.Admiral, fleet.Nation).Where(l => l.Slots.Any(s => s.ShipId == ship.Id))
                                .Select(FleetView.YearsText).Distinct().ToList();
            if (hits.Count > 0) lines.Add($"{fleet.Name} — {string.Join(", ", hits)}");
        }
        _users.Text = lines.Count > 0 ? string.Join("\n", lines) : "이 선박을 쓰는 함대가 없습니다. 「함대」 탭에서 넣을 수 있습니다.";
    }

    /// <summary>칸들을 선박으로 거둔다. 고른 선박이 없으면 null.</summary>
    private ShipDesign? Collect()
    {
        if (_ship is not { } now) return null;
        static int Number(NumericSpinner spin)
        {
            spin.Commit();
            return (int)spin.Value;
        }
        static int? Chosen(ComboBox box) => box.SelectedValue is int v && v != None ? v : null;

        int hull = _hull.SelectedValue is int id ? id : 0;
        int[] sails = [.. _sails.Select(s => Chosen(s) ?? Ship.NoSail)];
        var spec = new FleetShip(Hull.Rows[hull].Key, Number(_hp), Number(_speed), Number(_capacity), sails,
                                 Chosen(_gun), Number(_guns), Number(_crew), Chosen(_figurehead));
        return now with { Name = _name.Text.Trim(), Spec = spec, Note = _note.Text.Trim() };
    }

    /// <summary>저장하지 않은 고침이 있는지.</summary>
    public bool Dirty
    {
        get
        {
            if (!Mine) return false;
            static string Of(ShipDesign s) => System.Text.Json.JsonSerializer.Serialize(s with { Note = s.Note ?? "", Spec = s.Spec with { ShipId = null } });
            return Collect() is not { } ship || Of(ship) != Of(_ship!);
        }
    }

    /// <summary>고친 것이 있으면 버려도 되는지 묻는다.</summary>
    public bool MayLeave() =>
        !Dirty || MessageBox.Show(Window.GetWindow(this)!, "저장하지 않은 고침이 있습니다. 버릴까요?", Caption, MessageBoxButton.YesNo) == MessageBoxResult.Yes;

    private void New() => Add("새 선박", ShipTable.Fill(FleetShip.Of(Math.Max(0, _filter.SelectedIndex - 1))), "", "새 선박을 만들었습니다");

    private void Duplicate()
    {
        if (_ship is { } source) Add($"{source.Name} 복사본", source.Spec, source.Note ?? "", $"「{source.Name}」 을 복제했습니다");
    }

    private void Add(string name, FleetShip spec, string note, string said)
    {
        if (!MayLeave()) return;
        string free = name;
        for (int n = 2; ShipTable.FindByName(free) != null; n++) free = $"{name} {n}";
        var ship = new ShipDesign($"ship-{Guid.NewGuid().ToString("N")[..8]}", free, spec, note);
        if (ShipTable.Save(ship) is { } why) { _status.Text = $"만들지 못했습니다 — {why}"; return; }
        Fill(ship.Id);
        Load(ship);
        _status.Text = $"{said} — 칸을 고친 뒤 「저장」을 눌러 주세요.";
    }

    private void Save()
    {
        if (Collect() is not { } ship) { _status.Text = "선박을 골라 주세요."; return; }
        if (ShipTable.Save(ship) is { } trouble) { _status.Text = $"적지 못했습니다 — {trouble}"; return; }
        Fill(ship.Id);
        Load(ship);
        _status.Text = $"「{ship.Name}」 을 적었습니다. 이 선박을 쓰는 함대에도 바로 바뀝니다. 이미 저장한 발견물 · 퀘스트는 다시 저장해야 합니다.";
    }

    private void Delete()
    {
        if (!Mine || _ship is not { } ship) return;
        if (MessageBox.Show(Window.GetWindow(this)!, $"「{ship.Name}」 을 지울까요?", Caption, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        Drop(ship);
    }

    private void Drop(ShipDesign ship)
    {
        if (ShipTable.Delete(ship.Id) is { } why) { _status.Text = $"지우지 못했습니다 — {why}"; return; }
        Fill(ShipTable.Base[0].Id);
        Load(ShipTable.Base[0]);
        _status.Text = $"「{ship.Name}」 을 지웠습니다.";
    }

    /// <summary>화면 밖 시험(<c>CDS_SHIPTEST=1</c>) — 전투용 코구를 복제해 고쳐 저장하고, 함대에 넣고, 선박을 다시 고쳐 함대가 따라오는지, 쓰는 동안 안 지워지는지 본다.</summary>
    internal string RunForTest()
    {
        var said = new List<string>();
        Load(ShipTable.Find("cog-culverin")!);
        Duplicate();
        string id = _ship!.Id;
        (_name.Text, _hp.Value) = ("시험 코구", 33);
        said.Add($"고침 {Dirty}");
        Save();
        said.Add($"{_status.Text} 고침 {Dirty}");
        said.Add("함대 저장 " + (FleetTable.Save(new Fleet("test-fleet", "시험 함대", 262, 11, [ShipTable.Find(id)!.Ship, ShipTable.Stock(Hull.Dhow)])) ?? "됨"));
        _hp.Value = 35;
        Save();
        said.Add("함대의 배 " + string.Join(",", FleetTable.FindByName("시험 함대")!.Ships!.Select(s => $"{ShipTable.NameOf(s)}/{s.HullName}/내구 {s.Hp}/대포 {s.Gun}")));
        Drop(_ship!);
        said.Add(_status.Text);
        _hull.SelectedValue = Hull.Galleon;
        said.Add($"선체를 갤리온으로 — 내구 {_hp.Value} · 문수 {_guns.Value} · 승원 {_crew.Value} · 대포 {_gun.Text}");
        said.Add("빈칸 " + string.Join(",", ShipTable.All.Where(s => s.Spec is { Hp: null } or { Speed: null } or { Capacity: null } or { Sails: null } or { Gun: null } or { Guns: null } or { Crew: null }).Select(s => s.Id)) + $" / 모두 {ShipTable.All.Count()}종");
        (_hp.Value, _guns.Value, _crew.Value) = (999, -5, 0);
        said.Add($"한계 밖 999 · -5 · 0 → 내구 {_hp.Value} · 문수 {_guns.Value} · 승원 {_crew.Value}");
        // 단추와 글자 — 위 단추 한 번, 그다음 숫자가 아닌 글을 치면 되돌아오고, 숫자를 치고 바로 거두면 그 값이다.
        _speed.ApplyTemplate();
        double was = _speed.Value;
        ((System.Windows.Controls.Primitives.ButtonBase)_speed.Template.FindName("PART_UpButton", _speed)).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        var typed = (TextBox)_speed.Template.FindName("PART_TextBox", _speed);
        double up = _speed.Value;
        typed.Text = "가";
        int? junk = Collect()!.Spec.Speed;
        typed.Text = "60";
        said.Add($"추진력 {was} → 위 단추 {up} → 글자 「가」 {junk} → 「60」 {Collect()!.Spec.Speed}");
        Load(ShipTable.Find(id)!);
        said.Add("해전 줄 " + (SeaTerms.Parse("사략 함대 배 전투용 코구x2,갤리온") is var t && t.Error == null
            ? string.Join(",", t.Ships.Select(s => $"{s.ShipId}:{s.Gun}:{s.Guns}:{s.Crew}")) : t.Error) + " / " + SeaTerms.Parse("사략 함대 배 시험 코구").Error);
        return string.Join("\n    ", said);
    }
}
