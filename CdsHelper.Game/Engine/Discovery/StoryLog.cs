using CdsHelper.Game.Engine.Disev;
using CdsHelper.Support.Local.Models;

namespace CdsHelper.Game.Engine.Discovery;

/// <summary>
/// 초심자(EASY) 캐릭터의 개인 이야기(이야기0·이야기1)를 맡는다 — 지금 틀 파트를 찾아 주고, 튼 뒤 진행을 적는다.
/// </summary>
/// <remarks>
/// 원본은 이야기 책마다 <b>진행 카운터 하나</b>만 둔다(이야기 관리자 <c>0x00629898</c> 의 첫 칸).
/// 그 값이 곧 <b>돌릴 파트 번호</b>다 — 사건이 나면 <c>0x0040D0B0(맥락, 책, 카운터)</c> 가 그 번호의 파트
/// 하나만 열어 슬롯 조건을 잰다. 다른 파트는 아예 안 본다.
/// <code>
///   06      카운터 += 1   (0x00408B2F → 0x004AB49E)
///   04      카운터 = −1   (0x004089EC → 0x004AB4A6) — 책이 끝나 더는 사건이 안 난다(0x004AB5A3)
/// </code>
/// 파트 머리의 <c>Step</c> 칸은 원본이 안 읽는다. 예전에는 <c>Step == 0</c> 인 파트마다 딴 장으로 쳐
/// 동시에 후보로 올렸더니, 파트 10(「코론이라는 제노바인이…」)이 판을 열자마자 떴다.
/// </remarks>
public static class StoryLog
{
    /// <summary>
    /// 지금 자리에서 열리는 이야기 파트 — 카운터가 가리키는 그 파트의 조건이 맞을 때만. 없으면 null.
    /// </summary>
    /// <param name="building">지금 들어온 건물 코드. 건물 밖(도시만 들어왔을 때)이면 -1.</param>
    public static int? NextPart(Player player, Game game, int building) =>
        NextPart(player, game, building >= 0
            ? DisevEvent.EnterBuilding(player.CityId, building)
            : DisevEvent.EnterCity(player.CityId));

    /// <summary>그 사건(<see cref="DisevEvent"/>)에서 열리는 이야기 파트. 없으면 null.</summary>
    public static int? NextPart(Player player, Game game, DisevEvent ev) =>
        player.ActiveStoryBook is { } cache ? NextPart(player, game, ev, cache) : null;

    /// <summary>
    /// 직업과 상관없이 <b>모두에게</b> 도는 전역 대본들 — 개인 이야기와 같은 단계 카운터(<see cref="Player.StoryProgress"/>)로 돈다.
    /// 지금은 모드 「작위」의 대본 하나다(<see cref="Town.Nobility"/>).
    /// </summary>
    /// <summary>마을 사람 대사 대본(exe-tables/마을대사.json).</summary>
    public const string TownTalkBook = "마을대사";

    /// <summary>
    /// 제노바 저항 대본(exe-tables/genoa-resistance.json, 「제노바저항」) — 원본에 없는 퀘스트다(요청, 2026-10-25).
    /// 역사 대본이 제노바를 프랑스에 넘긴 뒤(1507년 5월) 제노바 여관에 들면 옛 총독 자노·프레고소(후원자 51)가
    /// 저항 자금 금화 10만닢을 청한다(파트 0 — 대 주면 명성 +300). 파트 1 은 역사 대본 파트 52(1521년 6월 이탈리아 전쟁 ·
    /// 1523년 11월 제노바 회복)와 잇는다 — 1522년부터 제노바 여관에서 해방 전쟁(시민군 800 을 빌린 육상전)에 나서 이기면
    /// 제노바를 제노바 공화국으로 돌리고 총독부를 세운다(금화 +20만 · 명성 +1000). 나서지 않았는데 1523년 11월 역사 대본이
    /// 제노바를 되찾았으면 다시 선 총독부에서 고마움을 전한다(명성 +500). 그 전에는 여관에서 때를 기다리자고 한다.
    /// </summary>
    public const string GenoaBook = "제노바저항";

    /// <summary>
    /// 황형의 부탁(exe-tables/hwang-request.json, 「황형부탁」) — 원본에 없는 퀘스트다(요청). 1500~1518년 한양 술집에 들면
    /// 더한 인물 황형(286)이 남해안 왜구 토벌을 청한다 — 해전(인물 208)에 이기면 「대화만」에서 「고용 가능」이 된다(77 0D).
    /// </summary>
    public const string HwangBook = "황형부탁";

    /// <summary>
    /// 미요시 유키나가의 부탁(exe-tables/miyoshi-request.json, 「미요시부탁」) — 원본에 없는 퀘스트다(요청). 1500~1517년 교토
    /// 술집에 들면 더한 인물 미요시 유키나가(287)가 떠돌이 무사단 토벌을 청한다 — 육상전(인물 254, 일본 병종)에 이기면 고용 가능이 된다.
    /// </summary>
    public const string MiyoshiBook = "미요시부탁";

    public static IEnumerable<string> GlobalBooks()
    {
        if (Town.Nobility.Enabled) yield return Town.Nobility.BookName;
        // 마을 사람 대사 — 단계를 안 올리는 책이라 파트 0 이 늘 걸린다. 슬롯마다 건물 · 명령 조건으로 가른다.
        yield return TownTalkBook;
        yield return GenoaBook;
        yield return HwangBook;
        yield return MiyoshiBook;
        // 사람이 지은 퀘스트(모드 「추가 퀘스트」) — 퀘스트 하나가 책 하나다.
        foreach (string quest in Local.Helpers.UserQuests.ActiveBooks) yield return quest;
    }

    /// <summary>그 책(<paramref name="cache"/>)에서 그 사건으로 열리는 파트. 없으면 null.</summary>
    public static int? NextPart(Player player, Game game, DisevEvent ev, string cache)
    {
        if (player.IsStoryArcClosed(cache)) return null;
        if (DisevRunner.Open(game.Directory, cache) is not { } book) return null;

        int part = PartOf(player, cache);
        if (part < 0 || part >= book.Count) return null;
        return DisevRunner.IsEligible(game, cache, part, ev) ? part : null;
    }

    /// <summary>
    /// 튼 파트의 뒤처리 — 대본이 <c>06</c> 을 겪은 만큼 카운터를 올리고, <c>04</c> 를 겪었으면 책을 닫는다.
    /// </summary>
    /// <remarks><see cref="DisevRunner.Run(System.Windows.Window, Game, string, int, int)"/> 바로 뒤에 불러야 한다.</remarks>
    public static void Advance(Player player, Game game, string cache, int partIndex)
    {
        if (DisevRunner.LastStoryArcCompleted)
        {
            player.CloseStoryArc(cache);
            return;
        }
        if (DisevRunner.LastStepsAdvanced > 0)
            player.SetStoryStep(cache, partIndex + DisevRunner.LastStepsAdvanced);
    }

    /// <summary>
    /// 그 책의 카운터. 장(章)마다 따로 적던 예전 세이브(<c>"이야기1:0"</c>)는 첫 장 값을 그대로 받는다 —
    /// 첫 장은 파트 0 부터라 그 진행도가 곧 파트 번호다.
    /// </summary>
    private static int PartOf(Player player, string cache)
    {
        if (player.StoryProgress.TryGetValue(cache, out int part)) return part;
        return player.StoryStepOf($"{cache}:0");
    }
}
