using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CdsHelper.Game.Local.Helpers;
using CdsHelper.Support.Local.Models;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 부하편성 창 — 부관·항해사·측량사·통역 네 자리를 보여 주고 서로 바꾸게 한다.
/// </summary>
/// <remarks>
/// 여관과 술집의 "부하편성" 으로 연다. 게임 화면을 그대로 옮겼다.
/// <code>
///   ┌ 부하편성 ────────────┐
///   │ 부관  : 후안·데·에스칸데 │
///   │ 항해사 : 나코다·이스마엘  │
///   │ 측량사 : 샤비에르·데·야소 │   <- 한 줄을 누르면 남색으로 잡힌다
///   │ 통역  : 안토니오·피가페따 │
///   └──────────────────┘
///        [결정]   [중단]
/// </code>
/// <b>두 줄을 눌러 자리를 맞바꾼다.</b> 먼저 누른 줄이 잡히고, 다음 줄을 누르면 둘이
/// 바뀌면서 잡힘이 풀린다. 같은 줄을 다시 누르면 그냥 놓는다.
///
/// 자리 이름은 게임 EXE 의 표(<c>0x00571038</c>) 차례 그대로다.
///
/// 바꾼 것은 <b>결정을 눌러야</b> 들어간다. 중단하면 들어올 때 그대로 되돌린다 —
/// 원본도 두 단추를 그렇게 가른다.
///
/// 결정을 누르면 <b>부관·통역 자리의 사람이 제독과 말이 3 이상 통하는지</b> 본다
/// (<c>0x00453F6D</c> ~ <c>0x00453FCD</c>, <c>0x00478050(제독, 그 사람)</c>). 안 통하면
/// 「말이 통하지 않는 자는 부관(통역)이 될 수 없습니다!」를 내고 창으로 되돌아간다 — 창을 안 닫는다.
///
/// 사람이 앉은 줄을 <b>오른쪽 단추</b>로 누르면 그 이름을 제목으로 「정보를 본다 / 그만둔다」
/// (<c>0x0055AB10</c> · <c>0x0055AB20</c>) 두 줄 창이 뜨고, 「정보를 본다」면 그 사람의 인물정보 판
/// (<c>0x0046DBC0</c>)이 열린다(<c>0x00453970</c> — 목록 틀 <c>0x004B52D8</c> 이 사건 2 에 부른다).
/// 빈 자리는 아무 일도 없다.
/// </remarks>
public sealed class MateRosterDialog : GameWindow
{
    /// <summary>줄 속 칸 — 자리 이름 · 콜론 · 사람. 자리 이름은 폭을 맞춰 콜론을 세로로 세운다.</summary>
    private static readonly GameListColumn[] Columns =
    [
        new(GameListDock.Left, new Thickness(6, 0, 6, 0), 64, HorizontalAlignment.Right),
        new(GameListDock.Left, new Thickness(8, 0, 8, 0)),
        new(GameListDock.Fill, new Thickness(6, 0, 6, 0)),
    ];

    private readonly Player _player;

    /// <summary>말을 잴 인물 표. 없으면 막지 않는다.</summary>
    private readonly IReadOnlyList<PersonTable.Row>? _people;

    /// <summary>부관 · 통역 자리와, 거기 앉는 데 드는 말 수준(<c>0x00453F8B</c> 의 <c>cmp eax, 3</c>).</summary>
    private const int FirstMateSlot = 0, InterpreterSlot = 3, FluentTongue = 3;

    /// <summary>들어올 때의 자리. 중단하면 이대로 되돌린다.</summary>
    private readonly string[] _before;

    /// <summary>들어올 때 자리마다의 인물 번호 — 중단하면 이름과 함께 되돌린다.</summary>
    private readonly int[] _beforeIds;

    private readonly GameList _list;

    /// <summary>인물정보 판을 찾을 게임. 없으면 오른쪽 단추가 아무 일도 안 한다.</summary>
    private readonly Engine.Game? _game;

    private MateRosterDialog(Player player, IReadOnlyList<PersonTable.Row>? people, Engine.Game? game)
    {
        _player = player;
        _game = game;
        _people = people;
        _before = [.. player.Mates];
        _beforeIds = [.. player.MateIds];

        Title = "부하편성";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = GameUi.Back;

        // 두 줄을 눌러 자리를 맞바꾼다. 자료를 바꾸는 것은 여기 몫이라 바뀐 뒤에 다시 그린다.
        _list = new GameList(Columns, Cells, Player.MaxMates, lead: _game != null ? Face : null,
                             under: _game != null ? Stats : null, underLeft: 94,
                             underHead: _game != null ? JobOf : null) { Pick = GameListPick.Swap };
        _list.Swapped += (a, b) => { _player.SwapMates(a, b); _list.Refresh(); };
        if (_game != null) _list.RowRightClicked += AskInfo;

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 12),
        };
        buttons.Children.Add(new GameButton("결정", Decide, width: 110));
        // 모드 「부하 해고」 — 결정 오른쪽에 「해고」. 사람이 앉은 줄을 잡았을 때만 눌린다.
        if (Local.Settings.GameSettings.MateDismiss)
        {
            var fire = new GameButton("해고", () =>
            {
                int slot = _list.Selected;
                if (slot >= 0 && _player.MateAt(slot) is { Length: > 0 } who) Fire(slot, who);
            }, width: 110) { On = false };
            _list.SelectionChanged += () =>
                fire.On = _list.Selected >= 0 && _player.MateAt(_list.Selected).Length > 0;
            buttons.Children.Add(fire);
        }
        buttons.Children.Add(new GameButton("중단", Cancel, width: 110));

        var title = GameUi.TitleBar("부하편성", Cancel);
        GameUi.EnableDrag(this, title);

        var stack = new StackPanel { MinWidth = 330 };
        stack.Children.Add(title);
        stack.Children.Add(_list);
        stack.Children.Add(buttons);

        Content = new Border
        {
            Background = GameUi.Back,
            BorderBrush = GameUi.Edge,
            BorderThickness = new Thickness(2),
            Margin = new Thickness(4),
            Child = stack,
        };

        KeyDown += (_, e) => { if (e.Key is Key.Escape) Cancel(); };
    }

    /// <summary>줄 앞에 세우는 초상화 — 얼굴 조각(80x96)의 반이다(요청, 원본에는 이름뿐이다). 빈 자리는 칸만 비워 둔다.</summary>
    private FrameworkElement Face(int slot)
    {
        var box = new Border
        {
            Width = 42,
            Height = 50,
            Margin = new Thickness(4, 1, 0, 1),
            BorderBrush = GameUi.ItemEdge,
            BorderThickness = new Thickness(1),
        };
        if (_player.MateAt(slot).Length > 0 && _game?.MateInfoAt(slot) is { } mate && _game.MateFace(mate) is { } face)
        {
            var image = new Image { Source = Portraits.Bitmap(face), Width = 40, Height = 48 };
            System.Windows.Media.RenderOptions.SetBitmapScalingMode(image, System.Windows.Media.BitmapScalingMode.HighQuality);
            box.Child = image;
        }
        return box;
    }

    /// <summary>이름 밑에 적는 능력치 한 줄 — 인물정보 판과 같은 네 가지, 같은 값이다(요청). 빈 자리는 안 적는다.</summary>
    private string Stats(int slot)
    {
        if (_player.MateAt(slot).Length == 0 || _game?.MateInfoAt(slot) is not { } who) return "";
        return string.Join("  ", new[] { ("체력", who.Body), ("지력", who.Mind), ("무력", who.Might), ("매력", who.Charm) }
            .Select(s => $"{Lang.T(s.Item1)}{Ability.Display(s.Item2)}"));
    }

    /// <summary>자리 이름 밑에 적는 직업 — 인물정보 판과 같은 이름이다(요청). 빈 자리는 안 적는다.</summary>
    private string JobOf(int slot) =>
        _player.MateAt(slot).Length > 0 && _game?.MateInfoAt(slot) is { } who ? Lang.T(Engine.GameInfo.SheetOf(_game, who).Job) : "";

    /// <summary>줄 하나의 칸 글자 — 자리 · 콜론 · 사람. 빈 자리는 이름을 비운다.</summary>
    private IReadOnlyList<string> Cells(int slot) =>
        [Player.MateRoles[slot], ":", _player.MateAt(slot)];

    /// <summary>부관 · 통역 차례로 말을 재고(<c>0x00453F6D</c> · <c>0x00453FA1</c>), 다 되면 닫는다.</summary>
    private void Decide()
    {
        foreach (int slot in (int[])[FirstMateSlot, InterpreterSlot])
        {
            if (Tongue(_player.MateAt(slot)) >= FluentTongue) continue;
            GameDialog.Show(this, slot == FirstMateSlot
                ? "말이 통하지 않는 자는 부관이 될 수 없습니다!"      // 0x0055AB40
                : "말이 통하지 않는 자는 통역이 될 수 없습니다!");    // 0x0055AB70
            return;
        }
        Close();
    }

    /// <summary>
    /// 제독과 그 사람이 함께 잘하는 말의 수준 — 언어 열넷마다 낮은 쪽의 가장 큰 값(<c>0x00478050</c>).
    /// 빈 자리거나 표에 없으면 막지 않는다.
    /// </summary>
    private int Tongue(string name)
    {
        if (name.Length == 0 || _people?.FirstOrDefault(r => r.Name == name) is not { } row) return FluentTongue;
        int best = 0;
        for (int i = 0; i < Math.Min(row.Languages.Length, Skill.Languages.Length); i++)
            best = Math.Max(best, Math.Min(row.Languages[i], _player.TongueOf(Skill.Languages[i])));
        return best;
    }

    /// <summary>
    /// 오른쪽 단추 — 「정보를 본다 / 그만둔다」를 묻고 인물정보 판을 연다(<c>0x00453970</c>).
    /// 제목은 그 사람 이름이다(<c>0x004539ED</c> 가 이름을 <c>0x00469C40</c> 에 넘긴다).
    /// </summary>
    private void AskInfo(int slot)
    {
        if (_game == null) return;
        string name = _player.MateAt(slot);
        if (name.Length == 0) return;                                   // 0x004539B3 — 빈 자리
        if (ChoiceDialog.Pick(this, name, ["정보를 본다", "그만둔다"]) != 0) return;

        if (_game.MateInfoAt(slot) is { } mate)
            PersonInfoDialog.ShowMate(this, mate, Engine.GameInfo.SheetOf(_game, mate), _game.Directory);
        else
            NoticeDialog.Show(this, $"{name}의 자료를 찾지 못했다");
    }

    /// <summary>
    /// 해고한다(모드 「부하 해고」) — 재계약을 안 맺었을 때(PatronMenu.RecontractMates 의 NO)와 같다.
    /// 자리를 비우고 그 사람이 「또 일이 있으면 불러 주십시오!」 하고 떠난다. 그 뒤로는 여느 인물처럼 움직인다.
    /// </summary>
    private void Fire(int slot, string name)
    {
        if (!ConfirmDialog.Ask(this, $"{name}{GameUi.Josa(name, "을", "를")} 해고하시겠습니까?")) return;

        var face = _player.MateInfoAt(slot) is { } info ? _game?.MateFace(info) : null;
        int person = _player.MateIdAt(slot);   // 자리에 적힌 인물 번호
        _player.Dismiss(slot, person);
        PlayStats.Dismissed(person, name);
        _fired.Add(name);
        TalkDialog.Say(this, face, "", "또 일이 있으면 불러 주십시오!");
        // 잡아 둔 줄을 놓는다 — 빈 자리를 잡은 채로 두면 다음 누름이 맞바꾸기가 된다.
        _list.Rebuild(Player.MaxMates);
    }

    /// <summary>이 창에서 해고한 사람 — 중단해도 되돌리지 않는다.</summary>
    private readonly HashSet<string> _fired = [];

    /// <summary>들어올 때 자리로 되돌리고 닫는다. 해고한 사람은 되돌리지 않는다.</summary>
    private void Cancel()
    {
        for (int i = 0; i < _before.Length; i++)
            // 인물 번호도 함께 되돌린다 — 전에는 이름만 앉혀 번호가 −1 이 되었고, 부하 자료는 번호로 적어 두므로
            // 이 창을 열었다 닫기만 해도 부관 자료를 못 찾아(「자료 없음」) 육상전에서 부관 몫이 빠졌다.
            // 다시 켜면 이름으로 번호를 채워 돌아왔다(버그 리포트 #146 · #147 · #110 · #129).
            _player.SetMate(i, _fired.Contains(_before[i]) ? "" : _before[i], _beforeIds[i]);
        Close();
    }

    /// <summary>부하편성 창을 연다.</summary>
    /// <param name="people">부관·통역의 말을 잴 인물 표(<c>Game.World.People</c>). 없으면 막지 않는다.</param>
    /// <param name="game">오른쪽 단추의 인물정보 판을 찾을 게임. 없으면 그 단추가 쉰다.</param>
    public static void Show(Window owner, Player player, IReadOnlyList<PersonTable.Row>? people = null,
                            Engine.Game? game = null) =>
        new MateRosterDialog(player, people, game) { Owner = owner }.ShowDialog();
}
