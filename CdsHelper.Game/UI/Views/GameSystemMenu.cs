using System.IO;
using System.Windows;
using CdsHelper.Game.Engine;
using CdsHelper.Game.Local.Helpers;
using CdsHelper.Game.Local.Settings;
using CdsHelper.Game.Engine.Menu;
using CdsHelper.Game.Engine.Models;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 자택·여관의 "기능" 줄에서 뻗는 차림표 — 저장 · 로드 · 게임 종료 · 게임 재개.
/// </summary>
/// <remarks>
/// 도시 일이 아니라 <b>판 일</b>이다. 시설 차림표에서 뻗어 나올 뿐이라 도시 창 안에 들어
/// 있었는데, 하는 일은 판을 적고 첫 화면으로 돌아가는 것뿐이라 여기로 갈라 두었다.
///
/// 원본도 이 넷이 한 덩이다 — 저장 <c>0x004A2800</c> · 로드 <c>0x004A2830</c> ·
/// 게임 종료 <c>0x004A2860</c> 이 나란히 놓여 있고 고르는 자리가 <c>0x004A292B</c> 다.
/// </remarks>
internal static class GameSystemMenu
{
    /// <summary>기능 차림표를 짓는다.</summary>
    /// <param name="view">차림표를 낸 시설 창. 물음창의 주인이고, 첫 화면은 이 창의 주인이 낸다.</param>
    /// <param name="game">적을 판.</param>
    /// <param name="menu">차림표를 든 자리. 고르고 나면 접는다.</param>
    /// <remarks>
    /// 첫 줄은 <b>제 나라 도시면 「저장」, 남의 나라 도시면 「중단」</b>이다(<c>0x004A28F4</c> 가 제독 나라와
    /// 도시 나라를 견준다 — <c>0x00568DA8</c> · <c>0x00568DB0</c>). 중단은 적고 나서 첫 화면으로 간다.
    /// 우리는 <b>모항(자택이 있는 도시)</b>이면 나라가 달라도 「저장」이다 — 역사 대본이 모항을 남의 나라로 넘기면
    /// (1507년 제노바 → 프랑스) 자택에서 저장을 못 했다(제보).
    /// </remarks>
    public static GameMenu Build(Window view, Engine.Game game, GameMenuHost menu)
    {
        int here = game.Player.CityId;
        bool mine = here < 0 || here == game.Player.HomePort
                    || (game.CityRows?.NationOf(here) ?? game.Player.Nation) == game.Player.Nation;
        var rows = Facility.SystemMenu
            .Select(item => item == "저장" && !mine ? "중단" : item)
            .Select(item => (item, ActionOf(item, view, game, menu)));
        return new GameMenu([.. rows]);
    }

    private static Action? ActionOf(string item, Window view, Engine.Game game,
                                   GameMenuHost menu) => item switch
    {
        "저장" => () => Save(view, game, menu),
        // 남의 나라 도시에서는 「중단」이다(0x004A27D0) — 적고 나서 첫 화면으로 돌아간다.
        "중단" => () => Suspend(view, game, menu),
        "로드" => () => Load(view, menu),
        "게임 종료" => () => Quit(view, game, menu),
        "게임 재개" => menu.Close,
        _ => null,
    };

    /// <summary>
    /// 지금 판(소지금·날짜·있는 도시·배운 기술)을 적는다. 원본처럼 <b>겹쳐 쓸지 먼저 묻고</b>
    /// 다 적은 뒤에 겹쳐 썼다고 알린다 — 세이브 자리가 하나뿐이라 적는 일은 늘 겹쳐 쓰기다.
    /// 게임 폴더가 아니라 우리 자리에 쓴다 — <see cref="Engine.GameSave"/> 참고.
    /// </summary>
    /// <remarks>
    /// 원본의 <c>0x004A2800</c> 그대로다 — 물음(<c>0x00568CB8</c>) · 쓰기 · 알림(<c>0x00568CE0</c>).
    /// 물음에 YES 가 아니면 아무것도 쓰지 않고 그냥 돌아간다.
    /// </remarks>
    public static void Save(Window view, Engine.Game game, GameMenuHost menu)
    {
        // 적고 나도 기능 창은 그대로 있다 — 0x004A2800 이 돌아가면 0x004A2970 고리가 차림표를 다시 낸다.
        Save(menu.Window ?? view, game);
    }

    /// <summary>
    /// 시설 창 없이 저장한다 — 물음과 알림만 그 창 위에 낸다.
    /// </summary>
    /// <remarks>
    /// 자택 「기능 → 저장」이 밟는 차례와 같다. V 글쇠가 이 자리를 곧바로 부른다
    /// (<see cref="WorldMapWindow.SaveByKey"/>).
    /// </remarks>
    /// <returns>적기까지 갔는지(물음에 YES 를 골랐는지).</returns>
    public static bool Save(Window owner, Engine.Game game)
    {
        // 원본은 「데이터를 겹쳐 쓰겠습니다」다 — 세이브가 한 파일이라 앞의 것이 사라진다. 우리는 지난 것을
        // 열 칸까지 남기므로(GameSave.ManualSlots) 겹쳐 쓴다고 하지 않는다.
        // 모드 「세이브 칸 고르기」 — 열 칸 가운데 적을 칸을 고르고, 찬 칸이면 덮을지 한 번 더 묻는다(요청).
        int slot = 0;
        if (GameSettings.SaveSlotPick)
        {
            slot = PickSlot(owner);
            if (slot <= 0) return false;
            if (File.Exists(GameSave.SlotPath(slot))
                && !ConfirmDialog.Ask(owner, Lang.T($"{slot}번 칸에 겹쳐 쓰겠습니다. 좋습니까?"))) return false;
        }
        else if (!ConfirmDialog.Ask(owner, "데이터를 저장하겠습니다. 좋습니까?")) return false;

        string error = game.Save(slot: slot);
        ConfirmDialog.Tell(owner, error.Length == 0 ? "데이터를 저장했습니다."
                                                    : $"기록하지 못했다 — {error}");
        return true;
    }

    /// <summary>
    /// 세이브 칸 1~10 을 늘어놓고 적을 칸을 고르게 한다 — 모드 「세이브 칸 고르기」. 원본에 없는 창이다.
    /// </summary>
    /// <returns>고른 칸 번호(1부터). 그만두었으면 0.</returns>
    private static int PickSlot(Window owner)
    {
        static string Row(string no, string name, string city, string day, string at) =>
            GameUi.Pad(no, 5) + GameUi.Pad(name, 28) + GameUi.Pad(city, 12) + GameUi.Pad(day, 18) + at;

        var rows = GameSave.PickedSlots().Select((d, i) =>
        {
            string no = $"{i + 1,2}";
            if (d is null)
                return Row(no, File.Exists(GameSave.SlotPath(i + 1)) ? Lang.T("(못 읽음)") : Lang.T("(빈 칸)"), "", "", "");
            string name = !string.IsNullOrEmpty(d.Name) ? d.Name
                        : $"{d.Given} {d.Family}".Trim() is { Length: > 0 } full ? full : Lang.T("이름 없는 제독");
            if (d.Hardcore == true) name += "(H)";
            string city = string.IsNullOrEmpty(d.CityName) ? Lang.T(GameSave.PlaceOf(d)) : d.CityName;
            string day = d.Date == default ? "-" : Lang.T($"{d.Date.Year}년 {d.Date.Month,2}월 {d.Date.Day,2}일");
            return Row(no, name, city, day, $"{d.SavedAt:yyyy-MM-dd HH:mm}");
        }).ToList();

        int at = ListPickDialog.Pick(owner, rows, Lang.T("저장할 칸"), "",
                                     header: Row(Lang.T("칸"), Lang.T("캐릭터"), Lang.T("위치"), Lang.T("날짜"), Lang.T("저장한 시각")),
                                     listWidth: 680, preselect: 0);
        return at >= 0 && at < rows.Count ? at + 1 : 0;
    }

    /// <summary>
    /// 적어 둔 판을 도로 불러온다. 원본처럼 <b>한 번 묻고</b> 곧바로 불러온다.
    /// </summary>
    /// <remarks>
    /// 원본의 <c>0x004A2830</c> 이다 — 물음이 <c>0x00568CF8</c>("데이터를 불러 오겠습니다.
    /// 좋습니까?")다. YES 가 아니면 아무것도 안 한다.
    ///
    /// <b>지금 판은 사라진다</b> — 적어 두지 않은 것은 되돌릴 길이 없다. 원본도 그렇다.
    /// </remarks>
    public static void Load(Window view, GameMenuHost menu)
    {
        if (view.Owner is not WorldMapWindow map) { menu.Close(); return; }
        // 어느 칸을 열지 먼저 고르고 묻는다 — 손으로 적은 세이브가 열 칸까지 남는다.
        if (map.PickManualSave(menu.Window ?? view) is not { } file) return;
        if (!ConfirmDialog.Ask(menu.Window ?? view, "데이터를 불러 오겠습니다. 좋습니까?")) return;

        menu.Close();
        map.LoadGame(file);
    }

    /// <summary>
    /// 중단(<c>0x004A27D0</c>) — 물어보고 적은 뒤 첫 화면으로 돌아간다.
    /// </summary>
    private static void Suspend(Window view, Engine.Game game, GameMenuHost menu)
    {
        if (!ConfirmDialog.Ask(view, "이 시점에서 데이터를 저장하고 게임을 중단하겠습니다.")) return;

        string error = game.Save(suspended: true);
        if (error.Length > 0)
        {
            ConfirmDialog.Tell(view, $"기록하지 못했다 — {error}");
            return;
        }

        menu.Close();
        if (view.Owner is WorldMapWindow map) map.ReturnToTitle();
    }

    /// <summary>
    /// 게임을 그만두고 첫 화면으로 돌아간다. 게임도 창을 닫지 않고 첫 화면으로만 되돌아간다.
    /// </summary>
    /// <remarks>
    /// 되돌리는 일은 함대 창이 맡는다 — 시설 창은 그 창이 거느린 것이라 곧 닫힌다.
    /// 물어보고 나서 하는 것은 되돌릴 수 없기 때문이다(적어 두지 않은 것은 사라진다).
    ///
    /// 문구는 원본 것 그대로다(<c>0x00568D20</c>). <b>아직 저장하지 않은 판</b>이면 한 번 더 묻는다
    /// (<c>0x00568D38</c> · 상태비트 <c>0x005A4D18 &amp; 0x80</c>, 우리는 <see cref="Engine.Game.Unsaved"/>).
    /// </remarks>
    /// <param name="cityMenu">
    /// 도시 커맨드 창에서 불렀으면 그 창 — 물어보는 동안 감춰 두고, 종료하면 같이 닫는다. 예전에는 시설 창만 닫아
    /// 열한 줄짜리 커맨드 창이 물음 뒤에 그대로 떠 있었다.
    /// </param>
    public static void Quit(Window view, Engine.Game game, GameMenuHost menu, GameMenuHost? cityMenu = null)
    {
        if (view.Owner is not WorldMapWindow map) { menu.Close(); cityMenu?.Close(); return; }

        var shown = cityMenu?.Window;
        GameWindow.TrySetVisibility(shown, Visibility.Hidden);

        bool quit = ConfirmDialog.Ask(view, "게임을 종료하겠습니까?")
                    && (!game.Unsaved
                        || ConfirmDialog.Ask(view, "이 게임은 저장되어 있지 않습니다." + Environment.NewLine
                                                   + "이대로 종료해도 괜찮습니까?"));
        if (!quit)
        {
            if (shown is { IsLoaded: true })
            {
                GameWindow.TrySetVisibility(shown, Visibility.Visible);   // 닫히는 중이면 그대로 둔다(버그 리포트 #159)
                shown.Activate();
            }
            return;
        }

        // 오므라드는 것을 기다리지 않고 곧바로 닫는다 — 첫 화면 위에 창이 남으면 안 된다.
        shown?.Close();
        menu.Close();
        map.ReturnToTitle();
    }
}
