using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using CdsHelper.Game.Engine.Sea;
using CdsHelper.Game.Local.Helpers;
using CdsHelper.Support.Local.Models;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 함대를 보고 만드는 칸 — 함대마다 제독과 배를 보고, 내 함대를 만들고 고친다(<see cref="FleetTable"/>).
/// 함대 창(<see cref="FleetDialog"/>)과 커스텀 발견물 창(<see cref="UserDiscoveryDialog"/>)의 「함대」 탭이 함께 쓴다.
/// </summary>
/// <remarks>앱에 실린 함대는 보기만 한다 — 「복제」로 내 함대를 만들어 고친다. 배는 선체를 고르고 바꿀 칸만 적는다(<see cref="FleetShip"/>).</remarks>
public sealed class FleetPanel : UserControl
{
    private const string Caption = "함대";

    /// <summary>골라 쓰는 칸의 한 줄 — 번호와 이름.</summary>
    public sealed record Pick(int Id, string Name);

    /// <summary>고를 선박 한 줄.</summary>
    public sealed record ShipPick(string Id, string Name);

    /// <summary>배 표 한 줄 — 고르는 것은 선박 하나고, 나머지 칸은 그 선박의 값을 보여 주기만 한다.</summary>
    private sealed class Row : System.ComponentModel.INotifyPropertyChanged
    {
        private FleetShip _ship = ShipTable.Stock(0);
        private string? _guns, _crew;

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

        public Row(FleetShip ship) => _ship = ship;

        /// <summary>편성의 배 — 문수 · 승원이 그 제독이면 얼마인지까지 적는다.</summary>
        public Row(EnemyFleet.Slot s) : this(ShipTable.Find(s.ShipId)?.Ship ?? ShipTable.Stock(s.Hull)) =>
            (_guns, _crew) = (FleetView.RangeText(s.GunsLeast, s.GunsMost), FleetView.RangeText(s.CrewLeast, s.CrewMost));

        public FleetShip Ship => _ship;

        public string ShipId
        {
            get => _ship.ShipId ?? "";
            set
            {
                if (ShipTable.Find(value) is not { } picked) return;
                _ship = picked.Ship;
                PropertyChanged?.Invoke(this, new(""));
            }
        }

        private Ship? Built => _ship.ToShip();
        public string Id => ShipId;
        public string Hull => _ship.HullName;
        public string Hp => $"{Built?.MaxHp}";
        public string Speed => $"{Built?.MaxSpeed}";
        public string Capacity => $"{Built?.Capacity}";
        public string Sails => Built is { } ship ? FleetView.SailText([.. ship.Sails]) : "";
        public string Gun => _ship.Gun is not { } gun ? "자동" : Cannon.Of(gun)?.Name ?? "없음";
        public string Guns => _guns ?? (_ship.Gun is < 0 ? "0" : _ship.Guns is { } guns ? $"{guns}" : "자동");
        public string Crew => _crew ?? (_ship.Crew is { } crew ? $"{crew}" : "자동");
        public string Figurehead => _ship.Figurehead is { } head ? Figureheads.ShortName(head) : "없음";
    }

    /// <summary>편성 표 한 줄.</summary>
    private sealed record LineupRow(EnemyFleet.Lineup Lineup, string Years, string Count, string Ships, string Guns, string Now);

    private readonly Engine.Game _game;
    private readonly ListBox _list = new() { Width = 200, Margin = new Thickness(10, 10, 4, 4) };
    private readonly TextBox _name = new() { Width = 200, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBox _admiral = new() { Width = 200, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBox _note = new() { Width = 520, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly ComboBox _nation = new() { Width = 200, DisplayMemberPath = nameof(Pick.Name), SelectedValuePath = nameof(Pick.Id) };
    private readonly FleetPicture _picture = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _preview = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _status = new() { Margin = new Thickness(10, 4, 10, 8), TextWrapping = TextWrapping.Wrap };
    private readonly DataGrid _grid = new()
    {
        AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false, CanUserSortColumns = false,
        HeadersVisibility = DataGridHeadersVisibility.Column, SelectionMode = DataGridSelectionMode.Single, Margin = new Thickness(0, 6, 0, 0),
    };

    /// <summary>배를 정하지 않은 함대가 나올 수 있는 편성 모두 — 고른 줄의 배를 아래 배 표에 편다.</summary>
    private readonly DataGrid _lineups = new()
    {
        AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false, IsReadOnly = true, CanUserSortColumns = false,
        HeadersVisibility = DataGridHeadersVisibility.Column, SelectionMode = DataGridSelectionMode.Single, GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
        HorizontalGridLinesBrush = Brushes.LightGray, Margin = new Thickness(0, 6, 0, 0), MaxHeight = 236,
    };

    /// <summary>지금 편성 표가 누구의 것인지 — 제독이나 나라가 바뀌면 다시 편다.</summary>
    private string _lineupsOf = "";

    private readonly DataGridComboBoxColumn _shipColumn = new()
    {
        Header = "선박", SelectedValuePath = nameof(ShipPick.Id), DisplayMemberPath = nameof(ShipPick.Name), Width = new DataGridLength(135),
        SelectedValueBinding = new Binding(nameof(Row.ShipId)) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged },
    };
    private readonly Button _save, _delete, _addShip, _dropShip;

    private Fleet? _fleet;
    private List<Row> _rows = [];
    private bool _filling;

    /// <summary>마지막으로 적은 함대 이름. 없으면 null.</summary>
    public string? Saved { get; private set; }

    /// <param name="start">처음 펼칠 함대 이름.</param>
    /// <param name="close">「닫기」가 할 일. null 이면 단추를 안 낸다(탭에 든 때).</param>
    public FleetPanel(Engine.Game game, string? start = null, Action? close = null)
    {
        _game = game;
        Background = Brushes.White;

        _nation.ItemsSource = new List<Pick> { new(-1, "제독의 나라") }
            .Concat((game.Nations?.Nations ?? []).Where(n => n.Name.Length > 0).Select(n => new Pick(n.Id, n.Name))).ToList();

        _grid.Columns.Add(_shipColumn);
        foreach (var (title, path, width) in new[]
                 {
                     ("ID", nameof(Row.Id), 125.0), ("선체", nameof(Row.Hull), 80), ("내구", nameof(Row.Hp), 42), ("추진력", nameof(Row.Speed), 50),
                     ("용량", nameof(Row.Capacity), 42), ("돛", nameof(Row.Sails), 125), ("대포", nameof(Row.Gun), 72), ("문수", nameof(Row.Guns), 48),
                     ("승원", nameof(Row.Crew), 58), ("선수상", nameof(Row.Figurehead), 70),
                 })
            _grid.Columns.Add(Text(title, path, width));
        _lineups.Columns.Add(Text("나오는 해", nameof(LineupRow.Years), 110));
        _lineups.Columns.Add(Text("척수", nameof(LineupRow.Count), 45));
        _lineups.Columns.Add(Text("배", nameof(LineupRow.Ships), 270));
        _lineups.Columns.Add(Text("대포", nameof(LineupRow.Guns), 220));
        _lineups.Columns.Add(Text("지금", nameof(LineupRow.Now), 150));
        _lineups.SelectionChanged += (_, _) => ShowPreview();

        _addShip = Push("배 더하기", () =>
        {
            Commit();
            if (_rows.Count >= Fleet.MaxShips) { _status.Text = $"배는 {Fleet.MaxShips}척까지입니다."; return; }
            _rows.Add(new Row(_rows.LastOrDefault()?.Ship ?? ShipTable.Stock(Hull.Caravel)));
            Rebind();
        });
        _dropShip = Push("배 빼기", () =>
        {
            Commit();
            if (_grid.SelectedItem is not Row row || !_rows.Contains(row)) { _status.Text = "뺄 배를 골라 주세요."; return; }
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
                Line(Label("나라"), _nation, Label(" 배를 저절로 정할 때 선체와 대포를 고르는 나라입니다")),
                Line(Label("풀이"), _note),
                Line(_addShip, _dropShip, new TextBlock
                {
                    Text = "첫 줄이 기함입니다. 「선박」 칸에서 배를 고르세요. 배의 값은 「선박」 탭에서 고칩니다. 배를 정하지 않은 함대는 편성 표에서 그 해에 맞는 하나가 나오고, 문수와 승원은 제독 능력에 따라 달라집니다.",
                    MaxWidth = 690, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
                }),
            },
        };
        var preview = new Border
        {
            BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(1), Padding = new Thickness(8), Height = 246, Margin = new Thickness(0, 8, 0, 0),
            Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _preview },
        };
        var low = new DockPanel();
        DockPanel.SetDock(_picture, Dock.Left);
        low.Children.Add(_picture);
        low.Children.Add(preview);
        var body = new DockPanel { Margin = new Thickness(6, 6, 10, 4) };
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(low, Dock.Bottom);
        DockPanel.SetDock(_lineups, Dock.Top);
        body.Children.Add(head);
        body.Children.Add(low);
        body.Children.Add(_lineups);
        body.Children.Add(_grid);

        var bar = new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(10, 4, 10, 0),
            Children = { Push("새 함대", New), Push("복제", Duplicate), _save, _delete },
        };
        if (close != null) bar.Children.Add(Push("닫기", close));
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

        FillShips();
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

    private static DataGridTextColumn Text(string header, string path, double width) => new()
    {
        Header = header, Binding = new Binding(path) { Mode = BindingMode.OneWay }, IsReadOnly = true, Width = new DataGridLength(width),
    };

    /// <summary>「선박」 칸에서 고를 것들.</summary>
    private void FillShips() => _shipColumn.ItemsSource = ShipTable.All.Select(s => new ShipPick(s.Id, s.Name)).ToList();

    private void Commit() => _grid.CommitEdit(DataGridEditingUnit.Row, true);

    private bool Mine => _fleet != null && !FleetTable.IsBase(_fleet);

    private void Fill(string pick)
    {
        _filling = true;
        _list.Items.Clear();
        foreach (var f in FleetTable.All)
        {
            var item = new ListBoxItem { Content = FleetPicture.Line(_game, f.Admiral, FleetTable.IsBase(f) ? f.Name : $"● {f.Name}"), Tag = f };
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
        _rows = [.. (fleet.Ships ?? []).Select(s => new Row(s))];
        _name.IsReadOnly = _admiral.IsReadOnly = _note.IsReadOnly = !Mine;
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
        bool auto = _rows.Count == 0;
        _lineups.Visibility = auto ? Visibility.Visible : Visibility.Collapsed;
        _grid.IsReadOnly = !Mine || auto;
        _lineupsOf = "";
        _grid.ItemsSource = null;
        if (!auto) _grid.ItemsSource = _rows;
        ShowPreview();
    }

    /// <summary>칸들을 함대로 거둔다. 어긋났으면 null 이고 까닭을 준다.</summary>
    private Fleet? Collect(out string why)
    {
        why = "";
        if (_fleet is not { } now) { why = "함대를 골라 주세요."; return null; }
        int admiral = SeaTerms.PersonOf(_admiral.Text.Trim());
        if (admiral < 0 || SeaTerms.IsMonster(admiral)) { why = $"제독 「{_admiral.Text.Trim()}」 — 그런 인물이 없습니다."; return null; }
        return now with
        {
            Name = _name.Text.Trim(), Admiral = admiral, Nation = _nation.SelectedValue is int nation ? nation : -1,
            Ships = [.. _rows.Select(r => r.Ship)], Note = _note.Text.Trim(),
        };
    }

    private void ShowPreview()
    {
        if (_filling) return;
        if (Collect(out string why) is not { } fleet) { _preview.Text = why; _picture.Clear(); return; }
        var lineup = fleet.AutoShips ? ShowLineups(fleet) : null;
        _preview.Text = FleetView.Describe(_game, fleet.Admiral, fleet.Nation, fleet.Ships, lineup);
        _picture.Show(_game, fleet.Admiral, fleet.Nation, lineup != null ? FleetView.ShipsOf(lineup) : fleet.Ships);
    }

    /// <summary>편성 표를 채우고(제독 · 나라가 바뀐 때만) 고른 편성의 배를 배 표에 편다. 처음 고르는 것은 지금 해의 첫 편성이다.</summary>
    private EnemyFleet.Lineup? ShowLineups(Fleet fleet)
    {
        string whose = $"{fleet.Admiral}/{fleet.Nation}";
        if (whose != _lineupsOf)
        {
            _lineupsOf = whose;
            int year = _game.Player.Date.Year;
            var rows = FleetView.Lineups(_game, fleet.Admiral, fleet.Nation).Select(l => new LineupRow(
                l, FleetView.YearsText(l), $"{l.Slots.Count}", FleetView.CountText(l.Slots.Select(FleetView.ShipName)),
                FleetView.CountText(l.Slots.Select(s => Cannon.Of(s.Gun)?.Name ?? "")), l.Covers(year) ? $"● {year}년에 나옴" : "")).ToList();
            _filling = true;
            _lineups.ItemsSource = rows;
            _lineups.SelectedItem = rows.FirstOrDefault(r => r.Now.Length > 0);
            _filling = false;
        }
        var lineup = (_lineups.SelectedItem as LineupRow)?.Lineup;
        _grid.ItemsSource = lineup?.Slots.Select(s => new Row(s)).ToList();
        return lineup;
    }

    /// <summary>화면 밖 시험(<c>CDS_LINEUP=줄[,복제]</c>) — 편성 줄을 고르고 복제까지 해 본다.</summary>
    internal string LineupForTest(int row, bool copy)
    {
        _lineups.SelectedIndex = row;
        string said = $"{(_lineups.SelectedItem as LineupRow)?.Years} {_grid.Items.Count}척";
        if (copy) Duplicate();
        return $"{said} → {_fleet?.Name} · 배 {string.Join(",", _fleet?.Ships?.Select(ShipTable.NameOf) ?? [])} · 고침 남음 {Dirty} · {_status.Text}";
    }

    /// <summary>베낄 배들 — 배를 정하지 않은 함대면 고른 편성(다른 함대면 지금 해의 첫 편성)이다.</summary>
    private List<FleetShip>? ShipsToCopy(Fleet source)
    {
        if (!source.AutoShips) return source.Ships;
        var lineup = source.Key == _fleet?.Key ? (_lineups.SelectedItem as LineupRow)?.Lineup : null;
        lineup ??= FleetView.LineupsNow(_game, source.Admiral, source.Nation).FirstOrDefault();
        return lineup == null ? source.Ships : FleetView.ShipsOf(lineup);
    }

    /// <summary>저장하지 않은 고침이 있는지.</summary>
    public bool Dirty
    {
        get
        {
            Commit();
            if (!Mine) return false;
            // 배 목록은 참조로 견주므로 글로 바꿔 견준다. 선박은 id 만 본다 — 선박 값이 바뀐 것은 함대를 고친 것이 아니다.
            static string Of(Fleet f) => System.Text.Json.JsonSerializer.Serialize(f with
            {
                Ships = [.. (f.Ships ?? []).Select(s => s.ShipId != null ? new FleetShip("", ShipId: s.ShipId) : s)], Note = f.Note ?? "",
            });
            return Collect(out _) is not { } fleet || Of(fleet) != Of(_fleet!);
        }
    }

    /// <summary>다른 창(해전 넣기의 「함대 만들기…」)에서 바뀐 목록을 다시 읽는다. 고치던 것이 있으면 그대로 둔다.</summary>
    public void Reload()
    {
        FillShips();
        if (Dirty)
        {
            // 고치던 것은 두되, 선박 값이 바뀌었으면 새 값으로 보인다.
            _rows = [.. _rows.Select(r => new Row(ShipTable.Resolve(r.Ship)))];
            Rebind();
            return;
        }
        var now = FleetTable.All.FirstOrDefault(f => f.Key == _fleet?.Key) ?? FleetTable.Base[0];
        Fill(now.Key);
        Load(now);
    }

    /// <summary>고친 것이 있으면 버려도 되는지 묻는다.</summary>
    public bool MayLeave()
    {
        if (!Dirty) return true;
        return MessageBox.Show(Window.GetWindow(this)!, "저장하지 않은 고침이 있습니다. 버릴까요?", Caption, MessageBoxButton.YesNo) == MessageBoxResult.Yes;
    }

    public void New() => Add(new Fleet(Guid.NewGuid().ToString(), FreeName("새 함대"), Encounter.PirateLeader, Ships: [ShipTable.Stock(Hull.Caravel)]), "새 함대를 만들었습니다");

    /// <summary>그 함대를 바탕으로 내 함대를 만든다. 배를 정하지 않은 함대면 편성 하나로 표를 채워 고치기 쉽게 한다.</summary>
    public void NewFrom(Fleet source) =>
        Add(source with { Key = Guid.NewGuid().ToString(), Name = FreeName($"{source.Name} 복사본"), Ships = ShipsToCopy(source), Note = "" },
            $"「{source.Name}」 을 바탕으로 새 함대를 만들었습니다");

    private void Duplicate()
    {
        if (_fleet is not { } source) return;
        Add(source with { Key = Guid.NewGuid().ToString(), Name = FreeName($"{source.Name} 복사본"), Ships = ShipsToCopy(source) }, $"「{source.Name}」 을 복제했습니다");
    }

    private void Add(Fleet fleet, string said)
    {
        if (!MayLeave()) return;
        if (FleetTable.Save(fleet) is { } why) { _status.Text = $"만들지 못했습니다 — {why}"; return; }
        Saved = fleet.Name;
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
        Saved = fleet.Name;
        Fill(fleet.Key);
        Load(fleet);
        _status.Text = $"「{fleet.Name}」 을 적었습니다. 이 함대를 쓰는 발견물 · 퀘스트는 다시 저장해야 고친 내용이 담깁니다.";
    }

    private void Delete()
    {
        if (!Mine || _fleet is not { } fleet) return;
        if (MessageBox.Show(Window.GetWindow(this)!, $"「{fleet.Name}」 을 지울까요? 이미 저장한 발견물 · 퀘스트에는 그대로 남습니다.", Caption, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        if (FleetTable.Delete(fleet.Key) is { } why) { _status.Text = $"지우지 못했습니다 — {why}"; return; }
        if (Saved == fleet.Name) Saved = null;
        Fill(FleetTable.Base[0].Key);
        Load(FleetTable.Base[0]);
        _status.Text = $"「{fleet.Name}」 을 지웠습니다.";
    }
}
