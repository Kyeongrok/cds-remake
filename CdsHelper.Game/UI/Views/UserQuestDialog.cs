using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CdsHelper.Game.Local.Helpers;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 「추가 퀘스트」 창 — 사람이 지어 넣는 퀘스트(<see cref="UserQuests"/>)를 짓고 고치고, 파일로 내보내고 불러오고,
/// 클라우드에 올리고 남이 올린 것을 받는다(요청 — 백동수편 같은 모드의 퀘스트를 지어 넣는 기능). 원본에 없는 것이다.
/// </summary>
/// <remarks>
/// 왼쪽은 지어 둔 퀘스트(지금 게임에서의 형편을 함께), 오른쪽 「퀘스트」 탭은 퀘스트 칸과 단계 칸, 「공유 퀘스트」 탭은 클라우드 목록이다.
/// 단계의 대사는 커스텀 발견물 장면처럼 한 줄에 하나 — 「화자: 대사」와 「[금화] +1000」 따위 표지 줄이다.
/// 목록 맨 위 「(예제)」는 보기만 하고, 「복제」로 내 퀘스트를 만들어 고친다.
/// </remarks>
public sealed class UserQuestDialog : GameWindow
{
    private readonly Engine.Game? _game;
    private readonly ListBox _list = new() { Width = 250, Margin = new Thickness(10, 10, 6, 10) };
    private readonly TextBlock _status = new() { Margin = new Thickness(10, 4, 10, 8), TextWrapping = TextWrapping.Wrap };

    private readonly TextBox _title = Box(320), _author = Box(160), _summary = Area(54);
    private readonly ComboBox _license = new() { Width = 160, IsEditable = true };
    private readonly TextBlock _progress = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 560 };
    private readonly TextBlock _shareState = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 560 };

    private readonly ListBox _stepList = new() { Width = 250, Height = 120, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBox _stepTitle = Box(400), _yearFrom = Box(60), _yearTo = Box(60), _needItem = Box(200), _days = Box(60), _failText = Box(400);
    private readonly ComboBox _trigger = new() { Width = 200 };
    private readonly ComboBox _building = new() { Width = 220 };
    private readonly TextBlock _cityName = new() { VerticalAlignment = VerticalAlignment.Center, Width = 140, Margin = new Thickness(0, 0, 8, 0) };
    private readonly CheckBox _noContract = new() { Content = "후원자와 계약 중이 아닐 때만", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private readonly TextBox _lines = Area(220);

    private readonly ListBox _sharedList = new() { Width = 330, Height = 470, Margin = new Thickness(0, 0, 10, 0) };
    private readonly TextBlock _sharedDetail = new() { TextWrapping = TextWrapping.Wrap, Width = 380 };

    private readonly List<Button> _editors = [];
    private Button _save = null!, _remove = null!, _export = null!, _upload = null!, _reset = null!, _get = null!, _like = null!, _report = null!, _unshare = null!;

    private UserQuests.Quest? _editing;
    private bool _example;
    private List<UserQuests.Step> _steps = [];
    private int _stepAt = -1;
    private int _city = -1;
    private bool _filling;
    private List<QuestShare.Shared> _shares = [];

    private UserQuestDialog(Engine.Game? game)
    {
        _game = game;
        Title = "추가 퀘스트";
        Width = 1120;
        Height = 900;
        Background = Brushes.White;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        foreach (string license in UserDiscoveries.Licenses) _license.Items.Add(license);
        foreach (var (_, name) in UserQuests.Triggers) _trigger.Items.Add(name);

        // ── 퀘스트 탭 ──
        var form = new StackPanel { Margin = new Thickness(6, 10, 10, 4) };
        form.Children.Add(Line("제목", _title, Label("만든 이"), _author));
        form.Children.Add(Line("줄거리", _summary));
        form.Children.Add(Line("라이선스", _license));
        form.Children.Add(Line("진행", _progress, _reset = Push("이 게임의 진행 되돌리기", ResetProgress)));
        form.Children.Add(Line("클라우드", _shareState));
        form.Children.Add(new Separator { Margin = new Thickness(0, 8, 0, 8) });

        var stepButtons = new StackPanel();
        stepButtons.Children.Add(Edit("단계 더하기", AddStep));
        stepButtons.Children.Add(Edit("단계 빼기", RemoveStep));
        stepButtons.Children.Add(Edit("위로", () => MoveStep(-1)));
        stepButtons.Children.Add(Edit("아래로", () => MoveStep(1)));
        form.Children.Add(Line("단계", _stepList, stepButtons));
        form.Children.Add(Line("할 일", _stepTitle));
        form.Children.Add(Line("언제", _trigger, _noContract));
        form.Children.Add(Line("어디서", _cityName, Edit("도시 고르기…", PickCity), Edit("아무 도시", () => SetCity(-1)), _building));
        form.Children.Add(Line("연도", _yearFrom, Label("년부터"), _yearTo, Label("년까지 (0 은 따지지 않음)")));
        form.Children.Add(Line("필요 아이템", _needItem, Label("지니고 있어야 할 아이템 이름(비우면 따지지 않음)")));
        form.Children.Add(Line("기한", _days, Label("일 — 앞 단계를 마친 날부터 셉니다. 0 은 기한 없음(첫 단계는 쓰지 않음)")));
        form.Children.Add(Line("기한 넘김", _failText));
        form.Children.Add(Line("대사 · 일", _lines));
        form.Children.Add(Line("", Edit("초상화 고르기…", () =>
        {
            if (PortraitPickerDialog.ApplyToLine(this, _lines, _game?.Faces) is { } said) Tell(said);
        }), Edit("해전 넣기…", InsertSea), Edit("일기토 넣기…", InsertDuel)));
        form.Children.Add(new TextBlock
        {
            Margin = new Thickness(90, 0, 0, 8), Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap, Width = 720,
            Text = "한 줄에 하나씩 적습니다 — 「화자: 대사」(화자는 부관 · 술집 · 교역소 같은 시설 이름이나 인물 이름, 비우면 해설),"
                 + " 「[물음] 화자: 질문」 아래는 「예」를 고른 길이고 「[아니오]」 아래는 거절한 길입니다(거절하면 이 단계에 머뭅니다)."
                 + " 「[해전] …」(「해전 넣기…」로 함대 · 제독 · 배나 바다 괴물을 고릅니다) · 「[육상전] …」 · 「[일기토] 인물 이름 무대 모래」(「일기토 넣기…」) 아래는 이긴 길, 「[놓쳤을 때]」 아래는 진 길입니다."
                 + " 「[금화] +1000」 · 「[금화] -500」 · 「[명성] +100」 · 「[아이템] 이름」 · 「[아이템 회수] 이름」 · 「[날짜 경과] 5~9」 · 「[효과음] 번호」 · 「[게임 오버]」 ·"
                 + " 「[실패]」(뒤에 글을 붙이면 그 글을 알리고 퀘스트가 실패합니다)."
                 + " 표지 아래 갈래가 아닌 길을 끝까지 가면 이 단계를 마치고 다음 단계로 넘어갑니다. 마지막 단계를 마치면 퀘스트가 완료됩니다.",
        });

        _stepList.SelectionChanged += (_, _) =>
        {
            if (_filling) return;
            KeepStep();
            ShowStep(_stepList.SelectedIndex);
        };
        _trigger.SelectionChanged += (_, _) => _building.IsEnabled = !_example && !Others && _trigger.SelectedIndex == 0;

        // ── 공유 탭 ──
        var shared = new StackPanel { Margin = new Thickness(6, 10, 10, 4) };
        var sharedBar = new StackPanel { Orientation = Orientation.Horizontal };
        sharedBar.Children.Add(Push("목록 새로 받기", () => _ = LoadShared()));
        sharedBar.Children.Add(_get = Push("받아서 추가", () => _ = GetShared()));
        sharedBar.Children.Add(_like = Push("좋아요", () => _ = LikeShared()));
        sharedBar.Children.Add(_report = Push("신고", () => _ = ReportShared()));
        sharedBar.Children.Add(_unshare = Push("내 공유 내리기", () => _ = UnshareShared()));
        shared.Children.Add(sharedBar);
        var sharedBody = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        sharedBody.Children.Add(_sharedList);
        sharedBody.Children.Add(_sharedDetail);
        shared.Children.Add(sharedBody);
        _sharedList.SelectionChanged += (_, _) => ShowShared();

        var tabs = new TabControl { Margin = new Thickness(0, 10, 10, 6) };
        tabs.Items.Add(new TabItem { Header = "퀘스트", Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = form } });
        var sharedTab = new TabItem { Header = "공유 퀘스트", Content = shared };
        tabs.Items.Add(sharedTab);
        bool sharedLoaded = false;
        tabs.SelectionChanged += (_, e) =>
        {
            if (e.Source == tabs && tabs.SelectedItem == sharedTab && !sharedLoaded) { sharedLoaded = true; _ = LoadShared(); }
        };

        var body = new DockPanel();
        DockPanel.SetDock(_list, Dock.Left);
        body.Children.Add(_list);
        body.Children.Add(tabs);

        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 10, 6) };
        bar.Children.Add(Push("새 퀘스트", AddQuest));
        bar.Children.Add(Push("복제", Duplicate));
        bar.Children.Add(_save = Push("저장", Save));
        bar.Children.Add(_remove = Push("지우기", Remove));
        bar.Children.Add(Push("불러오기…", Import));
        bar.Children.Add(_export = Push("내보내기…", Export));
        bar.Children.Add(_upload = Push("클라우드에 올리기…", () => _ = Upload()));
        bar.Children.Add(Push("닫기", Close));

        var page = new DockPanel();
        DockPanel.SetDock(_status, Dock.Bottom);
        DockPanel.SetDock(bar, Dock.Bottom);
        page.Children.Add(_status);
        page.Children.Add(bar);
        page.Children.Add(body);
        Content = page;

        _list.SelectionChanged += (_, _) => { if (_list.SelectedItem is ListBoxItem { Tag: string uuid }) Show(uuid); };
        Loaded += (_, _) =>
        {
            Refresh(null);
            Tell(Local.Settings.GameSettings.ExtraQuests ? "" : "모드 「추가 퀘스트」가 꺼져 있어 지은 퀘스트가 게임에서 일어나지 않습니다.");
        };
    }

    /// <summary>창을 띄운다.</summary>
    public static void Open(Window owner, Engine.Game? game)
    {
        var window = new UserQuestDialog(game) { Owner = owner };
        window.ShowDialog();
    }

    // ── 칸 만들기 ────────────────────────────────────────────

    private static TextBox Box(double width) => new() { Width = width, Margin = new Thickness(0, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center };

    private static TextBox Area(double height) => new()
    {
        Width = 720, Height = height, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
    };

    private static TextBlock Label(string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };

    private static Button Push(string text, Action act)
    {
        var button = new Button { Content = text, Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 4, 6, 4) };
        button.Click += (_, _) => act();
        return button;
    }

    private Button Edit(string text, Action act)
    {
        var button = Push(text, act);
        _editors.Add(button);
        return button;
    }

    private static StackPanel Line(string head, params UIElement[] parts)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 3) };
        line.Children.Add(new TextBlock { Text = head, Width = 90, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 0, 0) });
        foreach (var part in parts) line.Children.Add(part);
        return line;
    }

    private void Tell(string text) => _status.Text = text;

    // ── 목록 ────────────────────────────────────────────────

    /// <summary>지금 게임에서의 형편 한 마디.</summary>
    private string StateText(UserQuests.Quest q)
    {
        if (_game?.Player is not { } player) return "";
        var (state, step) = UserQuests.StateOf(q, player);
        return state switch
        {
            UserQuests.State.Done => "완료",
            UserQuests.State.Failed => "실패",
            UserQuests.State.NotStarted => "시작 전",
            _ => UserQuests.DaysLeft(q, player) is int left
                ? $"{step + 1}/{q.Steps.Count}단계 · 남은 기한 {left}일" : $"{step + 1}/{q.Steps.Count}단계",
        };
    }

    private void Refresh(string? pick)
    {
        _list.Items.Clear();
        var example = new ListBoxItem { Content = UserQuests.Example.Title, Tag = UserQuests.Example.Uuid, Foreground = Brushes.DimGray };
        _list.Items.Add(example);
        foreach (var q in UserQuests.All)
        {
            string state = StateText(q);
            _list.Items.Add(new ListBoxItem { Content = state.Length > 0 ? $"{q.Title}  — {state}" : q.Title, Tag = q.Uuid });
        }
        var target = _list.Items.OfType<ListBoxItem>().FirstOrDefault(i => (string)i.Tag == pick)
                     ?? (_list.Items.Count > 1 ? (ListBoxItem)_list.Items[1] : example);
        _list.SelectedItem = target;
        Show((string)target.Tag);
    }

    private bool Others => !_example && _editing is { } q && QuestShare.IsOthers(q.Uuid);

    /// <summary>그 퀘스트를 칸에 채운다.</summary>
    private void Show(string uuid)
    {
        _example = uuid == UserQuests.Example.Uuid;
        _editing = _example ? UserQuests.Example : UserQuests.ByUuid(uuid);
        if (_editing is not { } q) return;
        _title.Text = q.Title;
        _author.Text = q.Author;
        _summary.Text = q.Summary;
        _license.Text = q.License;
        _steps = [.. q.Steps];
        _stepAt = -1;
        FillSteps(0);
        bool editable = !_example && !Others;
        foreach (var box in new[] { _title, _author, _summary, _stepTitle, _yearFrom, _yearTo, _needItem, _days, _failText, _lines })
            box.IsReadOnly = !editable;
        _license.IsEnabled = _trigger.IsEnabled = _noContract.IsEnabled = editable;
        _building.IsEnabled = editable && _trigger.SelectedIndex == 0;
        foreach (var b in _editors) b.IsEnabled = editable;
        _save.IsEnabled = editable;
        _remove.IsEnabled = _export.IsEnabled = !_example;
        _upload.IsEnabled = editable;
        _reset.IsEnabled = !_example && _game?.Player != null;
        _progress.Text = _example ? "예제는 고칠 수 없습니다 — 「복제」로 내 퀘스트를 만들어 고쳐 주세요."
            : StateText(q) is { Length: > 0 } s ? s : "게임 밖이라 진행을 모릅니다.";
        _shareState.Text = _example ? "" : QuestShare.StateOf(q.Uuid) switch
        {
            { Mine: false } st => $"다른 분이 올린 퀘스트(v{st.Rev})를 받은 것입니다 — 고칠 수 없습니다. 고쳐 쓰려면 「복제」해 주세요.",
            { Mine: true } st when QuestShare.ChangedSinceUpload(q.Uuid) => $"내가 올린 퀘스트(v{st.Rev}) — 올린 뒤 고친 것이 있습니다. 「클라우드에 올리기…」로 새 버전을 올려 주세요.",
            { Mine: true } st => $"내가 올린 퀘스트(v{st.Rev}) — 올린 그대로입니다.",
            _ => "아직 올리지 않았습니다.",
        };
    }

    // ── 단계 ────────────────────────────────────────────────

    private void FillSteps(int pick)
    {
        _filling = true;
        _stepList.Items.Clear();
        for (int i = 0; i < _steps.Count; i++) _stepList.Items.Add($"{i + 1}. {_steps[i].Title}");
        _filling = false;
        pick = Math.Clamp(pick, -1, _steps.Count - 1);
        _stepAt = -1;
        _filling = true;
        _stepList.SelectedIndex = pick;
        _filling = false;
        ShowStep(pick);
    }

    private void ShowStep(int index)
    {
        _stepAt = index;
        if (index < 0 || index >= _steps.Count)
        {
            foreach (var box in new[] { _stepTitle, _yearFrom, _yearTo, _needItem, _days, _failText, _lines }) box.Text = "";
            return;
        }
        var s = _steps[index];
        _stepTitle.Text = s.Title;
        _trigger.SelectedIndex = Math.Max(0, Array.FindIndex(UserQuests.Triggers, t => t.Kind == s.Trigger));
        _noContract.IsChecked = s.NoContract;
        _city = s.City;
        ShowCity(s.Building);
        _yearFrom.Text = s.YearFrom > 0 ? $"{s.YearFrom}" : "0";
        _yearTo.Text = s.YearTo > 0 ? $"{s.YearTo}" : "0";
        _needItem.Text = s.NeedItem.Length > 0 ? ItemName(s.NeedItem) ?? s.NeedItem : "";
        _days.Text = $"{s.Days}";
        _failText.Text = s.FailText;
        _lines.Text = string.Join("\n", s.Lines.Select(SceneText));
    }

    /// <summary>칸에 적은 단계를 단계 목록에 거둔다(읽기만 할 때는 안 거둔다).</summary>
    private void KeepStep()
    {
        if (_stepAt < 0 || _stepAt >= _steps.Count || _example || Others) return;
        static int N(TextBox box) => int.TryParse(box.Text.Trim(), out int v) ? Math.Max(0, v) : 0;
        _steps[_stepAt] = new UserQuests.Step(
            _stepTitle.Text.Trim(),
            UserQuests.Triggers[Math.Max(0, _trigger.SelectedIndex)].Kind,
            _city,
            _building.SelectedItem is ComboBoxItem { Tag: int code } ? code : -1,
            N(_yearFrom), N(_yearTo), _noContract.IsChecked == true,
            _needItem.Text.Trim().Length > 0 ? ItemRef(_needItem.Text.Trim()) : "",
            N(_days), _failText.Text.Trim(), ParseLines(_lines.Text));
        _filling = true;
        if (_stepAt < _stepList.Items.Count) _stepList.Items[_stepAt] = $"{_stepAt + 1}. {_steps[_stepAt].Title}";
        _filling = false;
    }

    private void AddStep()
    {
        KeepStep();
        _steps.Add(UserQuests.BlankStep(_city));
        FillSteps(_steps.Count - 1);
    }

    private void RemoveStep()
    {
        if (_stepAt < 0 || _steps.Count <= 1) { Tell("단계는 하나 이상 있어야 합니다."); return; }
        _steps.RemoveAt(_stepAt);
        int at = _stepAt;
        _stepAt = -1;
        FillSteps(Math.Min(at, _steps.Count - 1));
    }

    private void MoveStep(int by)
    {
        KeepStep();
        int at = _stepAt, to = at + by;
        if (at < 0 || to < 0 || to >= _steps.Count) return;
        (_steps[at], _steps[to]) = (_steps[to], _steps[at]);
        _stepAt = -1;
        FillSteps(to);
    }

    private void PickCity()
    {
        if (_game == null) { Tell("도시 표를 읽지 못했습니다 — 게임 안에서 창을 열어 주세요."); return; }
        if (CityPickerDialog.Pick(this, _game, _city >= 0 ? [_city] : [], 1) is not { } picked) return;
        SetCity(picked.Count > 0 ? picked[0] : -1);
    }

    private void SetCity(int city)
    {
        int building = _building.SelectedItem is ComboBoxItem { Tag: int code } ? code : -1;
        _city = city;
        ShowCity(building);
    }

    /// <summary>도시 이름과 건물 고르기 칸 — 도시를 골랐으면 그 도시의 건물, 아니면 건물 갈래들.</summary>
    private void ShowCity(int building)
    {
        _cityName.Text = _city < 0 ? "아무 도시" : _game?.CityName(_city) is { Length: > 0 } name ? name : $"도시 {_city}";
        _building.Items.Clear();
        _building.Items.Add(new ComboBoxItem { Content = "(아무 건물)", Tag = -1 });
        var rows = _game?.Buildings is { } table
            ? (_city >= 0
                ? table.InCity(_city).Select(b => (b.Code, Name: b.Name == b.Kind ? b.Kind : $"{b.Name} ({b.Kind})"))
                : table.Buildings.GroupBy(b => b.Code).Select(g => (Code: g.Key, Name: g.GroupBy(b => b.Kind).OrderByDescending(k => k.Count()).First().Key)))
              .DistinctBy(r => r.Code).OrderBy(r => r.Code).ToList()
            : [];
        foreach (var (code, label) in rows) _building.Items.Add(new ComboBoxItem { Content = label, Tag = code });
        if (building >= 0 && !rows.Any(r => r.Code == building)) _building.Items.Add(new ComboBoxItem { Content = $"건물 {building}", Tag = building });
        _building.SelectedItem = _building.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (int)i.Tag == building) ?? _building.Items[0];
    }

    // ── 대사 줄 ────────────────────────────────────────────

    private string? ItemName(string text)
    {
        string s = text.Trim();
        if (UserItems.IsReference(s)) return UserItems.ByUuid(s) is { } mine ? mine.Entry.Name : null;
        return int.TryParse(s, out int n) && _game?.Items?.Find(n) is { Name.Length: > 0 } item ? item.Name : null;
    }

    /// <summary>아이템을 적어 둘 글 — 앱에 실린 아이템은 번호, 지은 아이템은 UUID.</summary>
    private string ItemRef(string what)
    {
        if (Guid.TryParse(what, out _)) return what;
        if (int.TryParse(what, out int n)) return UserItems.ById(n) is { } numbered ? numbered.Entry.Uuid : what;
        if (_game?.Items?.Find(what) is { } built && built.Id < UserItems.NumberBase) return $"{built.Id}";
        return UserItems.All.FirstOrDefault(l => l.Entry.Name == what) is { } mine ? mine.Entry.Uuid : what;
    }

    /// <summary>해전 넣기 창을 띄운다.</summary>
    private void InsertSea() => InsertFight("[해전]", (game, now) => SeaBattlePickerDialog.Pick(this, game, now, _editing?.Fleets));

    /// <summary>일기토 넣기 창을 띄운다.</summary>
    private void InsertDuel() => InsertFight("[일기토]", (game, now) => DuelPickerDialog.Pick(this, game, now));

    /// <summary>싸움 줄을 짓는다 — 커서 줄이 같은 싸움이면 그 줄을 고치고, 아니면 커서 줄 뒤에 넣는다.</summary>
    private void InsertFight(string head, Func<Engine.Game, string, string?> pick)
    {
        if (_example || Others) return;
        if (_game == null) { Tell("인물 표를 읽지 못했습니다 — 게임 안에서 열어 주세요."); return; }
        var lines = _lines.Text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        int row = _lines.Text[..Math.Min(_lines.CaretIndex, _lines.Text.Length)].Count(c => c == '\n');
        bool had = lines[row].TrimStart().StartsWith(head);
        string now = had ? lines[row].Trim()[head.Length..].Trim() : "";
        if (pick(_game, now) is not { } terms) return;
        string line = $"{head} {terms}";
        if (had || lines[row].Trim().Length == 0) lines[row] = line; else lines.Insert(row + 1, line);
        _lines.Text = string.Join("\n", lines);
        Tell($"「{line}」 을 넣었습니다 — 그 아래는 이긴 길, 「[놓쳤을 때]」 아래는 진 길입니다. 「저장」을 눌러 주세요.");
    }

    private string SceneText(UserDiscoveries.SceneLine line) => line.Kind switch
    {
        "ask" => $"[물음] {UserDiscoveries.SpokenText(line)}",
        "no" => "[아니오]",
        "lose" => "[놓쳤을 때]",
        "gold" => $"[금화] {line.Text}",
        "fame" => $"[명성] {line.Text}",
        "item" => $"[아이템] {ItemName(line.Text) ?? line.Text}",
        "take" => $"[아이템 회수] {ItemName(line.Text) ?? line.Text}",
        "fail" => line.Text.Length > 0 ? $"[실패] {line.Text}" : "[실패]",
        "battle" => $"[해전] {line.Text}",
        "land" => $"[육상전] {line.Text}",
        "duel" => $"[일기토] {line.Text}",
        "gameover" => "[게임 오버]",
        "days" => $"[날짜 경과] {line.Text}",
        "sound" => $"[효과음] {line.Text}",
        _ => UserDiscoveries.SpokenText(line),
    };

    private static UserDiscoveries.SceneLine Spoken(string kind, string s) => UserDiscoveries.ParseSpoken(kind, s);

    private List<UserDiscoveries.SceneLine> ParseLines(string text)
    {
        var lines = new List<UserDiscoveries.SceneLine>();
        foreach (string raw in text.Split('\n'))
        {
            string s = raw.Trim();
            if (s.Length == 0) continue;
            static string After(string s, string head) => s[head.Length..].Trim();
            if (s.StartsWith("[물음]")) lines.Add(Spoken("ask", After(s, "[물음]")));
            else if (s == "[아니오]") lines.Add(new("no"));
            else if (s == "[놓쳤을 때]") lines.Add(new("lose"));
            else if (s.StartsWith("[금화]")) lines.Add(new("gold", null, After(s, "[금화]")));
            else if (s.StartsWith("[명성]")) lines.Add(new("fame", null, After(s, "[명성]")));
            else if (s.StartsWith("[아이템 회수]")) lines.Add(new("take", null, ItemRef(After(s, "[아이템 회수]"))));
            else if (s.StartsWith("[아이템]")) lines.Add(new("item", null, ItemRef(After(s, "[아이템]"))));
            else if (s.StartsWith("[실패]")) lines.Add(new("fail", null, After(s, "[실패]")));
            else if (s.StartsWith("[해전]")) lines.Add(new("battle", null, After(s, "[해전]") is { Length: > 0 } m ? m : "크라켄"));
            else if (s.StartsWith("[육상전]")) lines.Add(new("land", null, After(s, "[육상전]")));
            else if (s.StartsWith("[일기토]")) lines.Add(new("duel", null, After(s, "[일기토]")));
            else if (s == "[게임 오버]") lines.Add(new("gameover"));
            else if (s.StartsWith("[날짜 경과]")) lines.Add(new("days", null, After(s, "[날짜 경과]")));
            else if (s.StartsWith("[효과음]"))
            {
                string what = After(s, "[효과음]");
                lines.Add(new("sound", null, UserDiscoveries.SoundPart(what) is int part ? $"{part}" : what));
            }
            else lines.Add(Spoken("say", s));
        }
        return lines;
    }

    // ── 짓기 · 저장 ─────────────────────────────────────────

    /// <summary>칸들을 거둔다. 어긋났으면 null 이고 까닭을 아래에 적는다.</summary>
    private UserQuests.Quest? Collect()
    {
        if (_editing is not { } q) return null;
        KeepStep();
        if (string.IsNullOrWhiteSpace(_title.Text)) { Tell("제목이 비었습니다."); return null; }
        if (_steps.Count == 0) { Tell("단계가 없습니다."); return null; }
        for (int i = 0; i < _steps.Count; i++)
        {
            var s = _steps[i];
            if (s.Lines.Count == 0) { Tell($"{i + 1}단계: 대사가 없습니다."); return null; }
            if (s.Trigger == "sea" && s.City < 0) { Tell($"{i + 1}단계: 바다로 나설 때는 나설 도시를 골라 주세요."); return null; }
            if (s.YearFrom > 0 && s.YearTo > 0 && s.YearFrom > s.YearTo) { Tell($"{i + 1}단계: 연도가 거꾸로입니다."); return null; }
            if (s.NeedItem.Length > 0 && UserItems.Resolve(s.NeedItem) == null) { Tell($"{i + 1}단계: 필요 아이템 「{s.NeedItem}」을 찾지 못했습니다."); return null; }
            foreach (var line in s.Lines)
            {
                string? why = line.Kind switch
                {
                    "battle" when SeaTerms.Parse(line.Text, q.Fleets).Error is { } trouble => $"{i + 1}단계: 「[해전] {line.Text}」 — {trouble}.",
                    "duel" when DuelTerms.Parse(line.Text).Error is { } wrong => $"{i + 1}단계: 「[일기토] {line.Text}」 — {wrong}.",
                    "item" or "take" when UserItems.Resolve(line.Text) == null => $"{i + 1}단계: 아이템 「{line.Text}」을 찾지 못했습니다.",
                    "gold" or "fame" when UserQuests.Amount(line.Text) is null or 0 => $"{i + 1}단계: 「{SceneText(line)}」 — 수를 적어 주세요.",
                    "sound" when UserDiscoveries.SoundPart(line.Text) == null => $"{i + 1}단계: 효과음 「{line.Text}」 번호를 모릅니다.",
                    "days" when UserDiscoveries.DaysRange(line.Text) == null => $"{i + 1}단계: 날짜 경과 「{line.Text}」 — 「5」 나 「5~9」 처럼 적어 주세요.",
                    _ => null,
                };
                if (why != null) { Tell(why); return null; }
            }
        }
        return q with
        {
            Title = _title.Text.Trim(), Author = _author.Text.Trim(), Summary = _summary.Text.Trim(),
            License = _license.Text.Trim().Length > 0 ? _license.Text.Trim() : UserDiscoveries.DefaultLicense,
            Steps = [.. _steps],
        };
    }

    private void Save()
    {
        if (_example || Others || Collect() is not { } q) return;
        if (UserQuests.Compile(q, out string error) == null) { Tell($"대본으로 굽지 못했습니다 — {error}"); return; }
        if (UserQuests.Save(q) is { } why) { Tell($"적지 못했습니다 — {why}"); return; }
        Refresh(q.Uuid);
        Tell($"「{q.Title}」 을 적었습니다 — {q.Steps.Count}단계."
             + (Local.Settings.GameSettings.ExtraQuests ? "" : " 모드 「추가 퀘스트」를 켜야 게임에서 일어납니다."));
    }

    private void AddQuest()
    {
        var q = UserQuests.Blank(_author.Text.Trim());
        if (_game?.Player is { } player && player.CityId >= 0) q = q with { Steps = [UserQuests.BlankStep(player.CityId)] };
        if (UserQuests.Save(q) is { } why) { Tell($"적지 못했습니다 — {why}"); return; }
        Refresh(q.Uuid);
        Tell("새 퀘스트를 만들었습니다 — 칸을 채우고 「저장」을 눌러 주세요.");
    }

    private void Duplicate()
    {
        if (_editing is not { } q) return;
        if (!_example && !Others) KeepStep();
        var copy = q with
        {
            Uuid = Guid.NewGuid().ToString(),
            Title = _example ? q.Title.Replace("(예제) ", "") : $"{q.Title} (복제)",
            Steps = _example || Others ? [.. q.Steps] : [.. _steps],
        };
        if (UserQuests.Save(copy) is { } why) { Tell($"적지 못했습니다 — {why}"); return; }
        Refresh(copy.Uuid);
        Tell($"「{copy.Title}」 로 복제했습니다.");
    }

    private void Remove()
    {
        if (_example || _editing is not { } q) return;
        if (MessageBox.Show(this, Lang.T($"「{q.Title}」 을 지울까요? 되돌릴 수 없습니다."), Lang.T("추가 퀘스트"),
                            MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        UserQuests.Delete(q.Uuid);
        Refresh(null);
        Tell($"「{q.Title}」 을 지웠습니다. 클라우드에 올린 것은 「공유 퀘스트」 탭에서 따로 내립니다.");
    }

    private void ResetProgress()
    {
        if (_example || _editing is not { } q || _game?.Player is not { } player) return;
        string cache = UserQuests.CacheOf(q.Uuid);
        player.ForceStoryStep(cache, 0);
        player.SetStoryValue(UserQuests.DeadlineKey(cache), null);
        Refresh(q.Uuid);
        Tell($"이 게임에서 「{q.Title}」 을 처음부터 다시 할 수 있게 했습니다.");
    }

    private void Export()
    {
        if (_example || _editing is not { } q) return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = Lang.T("퀘스트 내보내기"), FileName = $"{q.Title}.cdsquest",
            Filter = Lang.T("퀘스트 (*.cdsquest)|*.cdsquest"),
        };
        if (dialog.ShowDialog(this) != true) return;
        Tell(UserQuests.Export(q.Uuid, dialog.FileName) is { } why ? $"내보내지 못했습니다 — {why}" : $"내보냈습니다 — {dialog.FileName}");
    }

    private void Import()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Lang.T("퀘스트 불러오기"), Filter = Lang.T("퀘스트 (*.cdsquest)|*.cdsquest|모든 파일 (*.*)|*.*"),
        };
        if (dialog.ShowDialog(this) != true) return;
        ImportFile(dialog.FileName, null);
    }

    private UserQuests.Quest? ImportFile(string path, int? rev)
    {
        var (q, message) = UserQuests.Import(path,
            (had, got) => MessageBox.Show(this, Lang.T($"같은 퀘스트 「{had.Title}」 이 있습니다. 「{got.Title}」 로 덮을까요?"), Lang.T("추가 퀘스트"),
                                          MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes,
            (had, got) => MessageBox.Show(this, Lang.T($"같은 아이템 「{had.Name}」 이 있습니다. 「{got.Name}」 로 덮을까요?"), Lang.T("추가 퀘스트"),
                                          MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes);
        if (q != null)
        {
            if (rev is int r) QuestShare.SetState(q.Uuid, new QuestShare.LocalState(false, r, UserQuests.ContentHash(q)));
            Refresh(q.Uuid);
        }
        Tell(message);
        return q;
    }

    // ── 클라우드 ────────────────────────────────────────────

    private async Task Upload()
    {
        if (_example || Others || _editing is not { } q) return;
        if (QuestShare.ChangedSinceUpload(q.Uuid) || UserQuests.ContentHash(q) != UserQuests.ContentHash(Collect() ?? q))
        {
            Tell("고친 것을 먼저 「저장」해 주세요.");
            return;
        }
        int rev = QuestShare.StateOf(q.Uuid)?.Rev ?? 0;
        if (ShareUploadDialog.Ask(this, q.Title, q.License, rev, quest: true) is not { } ask) return;
        _upload.IsEnabled = false;
        Tell("올리는 중…");
        string? why = await QuestShare.Upload(q.Uuid, ask.Note);
        _upload.IsEnabled = true;
        if (why != null) { Tell(Lang.T(why)); return; }
        Show(q.Uuid);
        Tell($"「{q.Title}」 을 클라우드에 올렸습니다 — 「공유 퀘스트」에서 다른 분들이 받을 수 있습니다.");
    }

    private async Task LoadShared()
    {
        _sharedList.Items.Clear();
        _sharedDetail.Text = Lang.T("목록을 받는 중…");
        var list = await QuestShare.List();
        if (list == null) { _sharedDetail.Text = QuestShare.ListFailure; _shares = []; return; }
        _shares = list;
        foreach (var s in list)
        {
            string have = UserQuests.ByUuid(s.Uuid) is null ? "" : QuestShare.StateOf(s.Uuid) is { } st && st.Rev < s.Revision ? "  ★새 버전" : "  ✓";
            _sharedList.Items.Add(new ListBoxItem { Content = $"{s.Title}  ♥{s.Likes} · ↓{s.Downloads}{have}", Tag = s.Uuid });
        }
        _sharedDetail.Text = list.Count == 0 ? Lang.T("아직 올라온 퀘스트가 없습니다.") : Lang.T("퀘스트를 고르면 줄거리가 보입니다.");
        ShowShared();
    }

    private QuestShare.Shared? PickedShare =>
        _sharedList.SelectedItem is ListBoxItem { Tag: string uuid } ? _shares.FirstOrDefault(s => s.Uuid == uuid) : null;

    private void ShowShared()
    {
        var s = PickedShare;
        _get.IsEnabled = _like.IsEnabled = _report.IsEnabled = s != null;
        _unshare.IsEnabled = s is { Mine: true };
        if (s == null) return;
        _like.Content = Lang.T(s.Liked ? "좋아요 취소" : "좋아요");
        _sharedDetail.Text = string.Join("\n",
            Lang.T($"「{s.Title}」 — {s.Steps}단계 · v{s.Revision}"),
            Lang.T($"만든 이: {(s.Author.Length > 0 ? s.Author : "(적지 않음)")} · 라이선스: {s.License}"),
            Lang.T($"좋아요 {s.Likes} · 받은 수 {s.Downloads} · 올린 게임 {s.Version} · {s.UpdatedAt[..Math.Min(10, s.UpdatedAt.Length)]}"),
            "",
            s.Summary);
    }

    private async Task GetShared()
    {
        if (PickedShare is not { } s) return;
        _get.IsEnabled = false;
        Tell("받는 중…");
        string? path = await QuestShare.Download(s.Uuid);
        _get.IsEnabled = true;
        if (path == null) { Tell("받지 못했습니다."); return; }
        try { ImportFile(path, s.Mine ? null : s.Revision); }
        finally { try { System.IO.File.Delete(path); } catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { } }
        await LoadShared();
    }

    private async Task LikeShared()
    {
        if (PickedShare is not { } s) return;
        if (await DiscoveryShare.Like(s.Uuid, !s.Liked) is null) { Tell("좋아요를 보내지 못했습니다."); return; }
        await LoadShared();
    }

    private async Task ReportShared()
    {
        if (PickedShare is not { } s) return;
        if (MessageBox.Show(this, Lang.T($"「{s.Title}」 을 신고할까요? 신고가 쌓이면 목록에서 숨습니다."), Lang.T("추가 퀘스트"),
                            MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        Tell(await DiscoveryShare.Report(s.Uuid, "quest") ? "신고했습니다." : "신고를 보내지 못했습니다.");
    }

    private async Task UnshareShared()
    {
        if (PickedShare is not { Mine: true } s) return;
        if (MessageBox.Show(this, Lang.T($"클라우드에서 「{s.Title}」 을 내릴까요? 이 PC 의 퀘스트는 남습니다."), Lang.T("추가 퀘스트"),
                            MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        if (!await DiscoveryShare.Delete(s.Uuid)) { Tell("내리지 못했습니다."); return; }
        QuestShare.ClearState(s.Uuid);
        Tell($"「{s.Title}」 을 클라우드에서 내렸습니다.");
        await LoadShared();
    }
}
