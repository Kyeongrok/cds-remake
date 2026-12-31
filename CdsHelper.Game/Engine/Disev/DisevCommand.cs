using System.Buffers.Binary;
using System.Text.Json.Nodes;
using CdsHelper.Game.Local.Helpers;

namespace CdsHelper.Game.Engine.Disev;

/// <summary>
/// 대본 명령 — 해석기(<c>0x004080F0</c>)가 부르는 <b>함수 이름</b>이다. 바이트 꼴과 인자는 <see cref="DisevCalls"/> 표가 짝짓는다.
/// </summary>
/// <remarks>
/// 대본은 작은 가상 기계 코드다. 명령 하나는 게임 함수 한 번 부르기고, 인자는 그 뒤 바이트(수·값 식·글)다.
/// 몇몇 호출은 <b>레지스터</b>에 값을 남긴다.
/// <code>
///   결과 [ebp-0x1C] (밑값 1)   AskYesNo · Minigame · PuzzleMinigame · LandBattle · SeaBattle · AbilityCheck · ClearResult
///   선택값 [ebp-0x44]          AskChoice · AskChoiceWide (고른 자리 + Base)
///   앞 조건 [ebp-0x14]         분기(43)의 조건식마다
/// </code>
/// 분기(<c>43 [조건식] [u16]</c>)는 조건식을 한 번 부르고 <b>거짓이면</b> 뛴다(<c>0x0040BCF9</c>). 조건식 이름도 여기 있다 —
/// 조건 덩이에서는 조건식이 홀로 불린다.
/// </remarks>
public enum DisevCall
{
    /// <summary>뜻을 모르는 바이트 — <c>Args.Bytes</c> 에 그대로 둔다.</summary>
    Raw,

    // ── 표시·연출 ─────────────────────────────────────────────
    OpenDiscovery, CloseDiscovery,
    Say, AskYesNo, SayBare, AskChoice, AskChoiceWide,
    ShowDStill, ShowEvStill, CloseImage, PlayVideo, PlayCgAnimation, SpecialEncounter,
    PlaySound, StopSound, HideDialog, ShowDialog, DelphiOracle,

    // ── 진행·등록 ─────────────────────────────────────────────
    Discover, SetDiscoveryName, InputDiscoveryName, GiveItem, AddEventItem, MarkEventItem, RemoveItem,
    GiveHint, AddCityRumor, AddCultureRumor, CreateCity, BuildSpecialBuilding, ActivateGoods, BuyCargoFrom, BuyCargo,

    // ── 상태 변경 ─────────────────────────────────────────────
    AddStat, SubStat, SetStat, SetStat22, HalveTroops, AddGold, SubGold, AddAffinity, SubAffinity,
    MeetPerson, MeetSponsor, SetHireable, HireInterpreter, SetAide, ChangeCityNation, SetCityNation, OccupyCity, ReleaseCity, RemoveCity, RemoveFacility,
    MoveEventTarget, DestroyNation, SetPlayerNation, SetNationEntry, SetCultureEntry, SetJob,

    // ── 판정·전투·미니게임·시간 ───────────────────────────────
    AbilityCheck, Duel, SetDuelSet, LandBattle, LandBattleCity, SetSeaFleet, AddFleetShip, SeaBattle, Minigame, PuzzleMinigame, PuzzleMinigame1A,
    Wait, AdvanceDays,

    // ── 끝 ───────────────────────────────────────────────────
    ClearResult, GameOver, EndDone, EndFailed, EndUnhandled, SkipSteps, NextStep, NextStepFF, AdvanceStep, CloseStory, EndEventCompletely, End,

    // ── 조건식 ───────────────────────────────────────────────
    Result, ResultFalse, LastConditionFalse, LastCondition, NoAide, HasAide, ChoiceIs, ChoiceIsNot,
    HintActive, HintInactive, HasItem, LacksItem, Discovered, NotDiscovered, DiscoveryDone, DiscoveryNotDone,
    YearAtLeast, YearBefore, YearAtMost, YearAfter, YearIs, YearBetween, YearOutside, YearMonthIs,
    InNation, InCity, NotInCity, InBuilding, NotInBuilding, BuildingCommand, SpeechIs, DiscoveryOpenIs, GoodsOnSale, GoodsNotOnSale, SponsorVisitEnded, HasFleet, NoFleet, EnteredCity, InCulture, PersonUnmet, PersonMet, SponsorActive, SponsorInactive,
    CityNationCheck, CityNationIs, CityStanding, CityGone, BuildingStanding, BuildingGone, LeftCityBySea, LeftCityOnLand,
    Story0, NotStory0, Story1, NotStory1, Unknown0015, NoContract, Or, RandomChance,
    GreaterThan, GreaterOrEqual, LessThan, LessOrEqual, EqualTo, NotEqualTo,
}

/// <summary>
/// 명령 표 — 호출 이름 ↔ 바이트 꼴 ↔ 인자. 읽기(<see cref="Decode"/>)와 짓기(<see cref="Encode"/>)가 이 표 하나를 쓴다.
/// </summary>
/// <remarks>
/// 꼴은 낱말로 적는다.
/// <code>
///   XX     그 바이트 그대로
///   u8 · u16 · u32   수 인자
///   expr   값 식 — 00 [u16] · 14|1A [u32] 상수 · 1C [u16] 상태값 · 20 [u32 폭][u32 시작] 난수 ·
///          08 [u16 도시] 15 [u16 교역품] 적재량 (0x00406D30)
///   say    [화자 태그 81 46] 글 00 — 인자 Speaker(또는 SpeakerTag)·Text
///   str    글 00 — 화자 없음
/// </code>
/// </remarks>
public static class DisevCalls
{
    private sealed record Spec(DisevCall Call, string[] Tokens, string[] Names, DisevCall? Inverse = null);

    private static Spec S(DisevCall call, string pattern, params string[] names) =>
        new(call, pattern.Split(' ', StringSplitOptions.RemoveEmptyEntries), names);

    private static Spec C(DisevCall call, DisevCall? inverse, string pattern, params string[] names) =>
        new(call, pattern.Split(' ', StringSplitOptions.RemoveEmptyEntries), names, inverse);

    /// <summary>본문 명령. 차례가 중요하다 — 앞의 것이 먼저 맞춰진다.</summary>
    private static readonly Spec[] Commands =
    [
        S(DisevCall.Say, "00 0A say"),
        S(DisevCall.AskYesNo, "0B 0A say"),
        S(DisevCall.SayBare, "0A say"),
        S(DisevCall.AskChoice, "10 0A say u8", "Base"),
        S(DisevCall.AskChoiceWide, "18 0A say u8", "Base"),
        S(DisevCall.SetDiscoveryName, "1F 0A str 0B u16", "Name", "Discovery"),
        S(DisevCall.InputDiscoveryName, "1F 0B u16 0A str", "Discovery", "Suffix"),
        S(DisevCall.AddCityRumor, "20 0A str 08 u16", "Text", "City"),
        S(DisevCall.AddCultureRumor, "20 0A str 19 u16", "Text", "Culture"),

        S(DisevCall.ShowDStill, "00 01 u16", "Id"),
        S(DisevCall.PlayVideo, "00 02 u16", "Id"),
        S(DisevCall.GiveItem, "00 05 u16", "Item"),
        S(DisevCall.PlayCgAnimation, "00 0C u16", "Id"),
        S(DisevCall.SpecialEncounter, "00 1E u16", "Scene"),
        S(DisevCall.ShowEvStill, "00 1F u16", "Id"),
        S(DisevCall.PlaySound, "0E 03 u16", "Id"),
        S(DisevCall.StopSound, "66 03 u16", "Id"),
        S(DisevCall.Minigame, "0E 04 u16", "Game"),
        S(DisevCall.PuzzleMinigame, "0E 14 u32 04 u16", "Discs", "Game"),
        S(DisevCall.PuzzleMinigame1A, "0E 1A u32 04 u16", "Discs", "Game"),

        S(DisevCall.Discover, "01 0B u16", "Discovery"),
        // 71 0B · 72 0B [발견물] — 원본에 없는 꼴. 그 발견물의 열림 깃발을 대본이 세우고 · 내린다(DiscoveryLog.IsOpen).
        S(DisevCall.OpenDiscovery, "71 0B u16", "Discovery"),
        S(DisevCall.CloseDiscovery, "72 0B u16", "Discovery"),
        // 77 0D [인물] — 원본에 없는 꼴. 「대화만」이던 그 인물을 「고용 가능」으로 바꾼다(부탁을 들어준 보답, 요청).
        S(DisevCall.SetHireable, "77 0D u16", "Person"),
        S(DisevCall.ActivateGoods, "01 15 u16", "Goods"),
        S(DisevCall.BuyCargoFrom, "5B 08 u16 15 u16", "City", "Goods"),
        S(DisevCall.BuyCargo, "5B 15 u16", "Goods"),
        S(DisevCall.AddEventItem, "05 05 u16", "Item"),
        S(DisevCall.MarkEventItem, "26 05 u16", "Item"),
        S(DisevCall.RemoveItem, "57 05 u16", "Item"),
        S(DisevCall.GiveHint, "05 0E u16", "Hint"),
        S(DisevCall.CreateCity, "26 08 u16", "City"),
        S(DisevCall.BuildSpecialBuilding, "26 10 u16 08 u16", "Building", "City"),
        S(DisevCall.DestroyNation, "22 00 u16", "Nation"),
        S(DisevCall.MeetPerson, "38 0D u16", "Person"),
        // 38 12 [후원자] — 그 후원자의 「첫 알현 전」 표(런타임 +0x28 비트 15)를 지운다(0x0040AACA → 0x004ADAC0(15)).
        // 그러면 문간 명성 관문(0x0044E740)이 그 후원자에게는 안 걸린다. 초심자 이야기가 파브리스·에란쪼를 이것으로 연다.
        S(DisevCall.MeetSponsor, "38 12 u16", "Sponsor"),
        S(DisevCall.HireInterpreter, "3D 0D u16", "Person"),
        // 40 0D [인물] — 그 인물을 부관 자리(0)에 앉힌다(0x0040B027 → 0x0047CC30(0, 인물)). 초심자의 롯꼬·후안이 이것으로 온다.
        S(DisevCall.SetAide, "40 0D u16", "Person"),
        S(DisevCall.OccupyCity, "23 08 u16", "City"),
        S(DisevCall.ReleaseCity, "25 08 u16", "City"),
        S(DisevCall.RemoveCity, "22 08 u16", "City"),
        S(DisevCall.RemoveFacility, "22 10 u16 08 u16", "Facility", "City"),
        S(DisevCall.MoveEventTarget, "3C 08 u16", "City"),
        S(DisevCall.ChangeCityNation, "26 1C 1A 00 08 u16", "City"),
        // 7B 08 [도시] [나라] — 원본에 없는 꼴. 그 도시를 그 나라 땅으로 돌리고 상태를 통상으로 둔다(역사 대본의 21 08 [도시] 00 [나라] 와 같은 셈).
        // 제노바 저항 대본이 해방 전쟁에 이기면 제노바를 제노바 공화국으로 돌린다.
        S(DisevCall.SetCityNation, "7B 08 u16 u16", "City", "Nation"),
        // 76 1C · 77 1C · 78 1C — 원본에 없는 꼴. 주인공의 나라를 바꾸고, 나라 · 문화권의 출입여부(0 자유 · 1 마을 막힘 · 2 항구까지 막힘)를 박는다.
        S(DisevCall.SetPlayerNation, "76 1C u16", "Nation"),
        // 7A [직업] — 주인공의 직업을 바꾼다(원본에 없는 명령). 루터가 서품을 받아 학생에서 사제가 된다.
        S(DisevCall.SetJob, "7A u16", "Job"),
        S(DisevCall.SetNationEntry, "77 1C u16 u16", "Nation", "Entry"),
        S(DisevCall.SetCultureEntry, "78 1C u16 u16", "Culture", "Entry"),

        S(DisevCall.AbilityCheck, "35 1C u16", "Stat"),
        S(DisevCall.Duel, "0C 0D u16", "Person"),
        S(DisevCall.SetDuelSet, "26 0F u16", "Set"),
        S(DisevCall.LandBattle, "2F 0D u16", "Person"),
        S(DisevCall.LandBattleCity, "2F 08 u16", "City"),
        S(DisevCall.SeaBattle, "0D 0D u16", "Person"),
        // 7D 00 [나라] · 7D 06 [배] — 원본에 없는 꼴. 바로 다음 해전(0D 0D)의 적 함대를 짓는 나라와 배를 정한다.
        // 배 칸은 FleetShip 이고 0xFFFF 는 「저절로」다(SeaTerms).
        S(DisevCall.SetSeaFleet, "7D 00 u16", "Nation"),
        S(DisevCall.AddFleetShip, "7D 06 u16 u16 u16 u16 u16 u16 u16 u16 u16",
          "Hull", "Hp", "Speed", "Capacity", "Sails", "Gun", "Guns", "Crew", "Figurehead"),

        S(DisevCall.AddGold, "19 14 u32", "Amount"),
        S(DisevCall.SubGold, "1A 14 u32", "Amount"),
        // 19|1A 12 [u16 후원자] 1C [u16 칸] [값 식] — 그 <b>후원자</b>의 칸을 더하고 뺀다(0x004093CD → 0x004AD810(후원자)).
        // 칸 0x1C 만 뜻이 있어 친밀도(+0x20)를 0~100 으로 자른다(0x00478530). 예전에는 후원자 자리를 16 00(에란쪼)으로
        // 못박아 지금 계약한 후원자에게 주었고, 개인 이야기 여덟 책의 딴 후원자(0·1·3·15·18·43·56·60)는 읽지도 못했다.
        S(DisevCall.AddAffinity, "19 12 u16 1C u16 expr", "Sponsor", "Stat", "Value"),
        S(DisevCall.SubAffinity, "1A 12 u16 1C u16 expr", "Sponsor", "Stat", "Value"),
        S(DisevCall.AddStat, "19 1C u16 expr", "Stat", "Value"),
        S(DisevCall.SubStat, "1A 1C u16 expr", "Stat", "Value"),
        S(DisevCall.SetStat, "26 1C u16 expr", "Stat", "Value"),
        S(DisevCall.SetStat22, "22 1C u16 expr", "Stat", "Value"),
        S(DisevCall.HalveTroops, "34 1C u16 expr", "Stat", "Value"),

        S(DisevCall.Wait, "29 1A u32", "Ticks"),
        S(DisevCall.AdvanceDays, "32 expr", "Days"),

        S(DisevCall.DelphiOracle, "31"),
        S(DisevCall.CloseImage, "33"),
        S(DisevCall.HideDialog, "48"),
        S(DisevCall.ShowDialog, "49"),
        S(DisevCall.ClearResult, "46"),
        S(DisevCall.GameOver, "4A"),
        S(DisevCall.EndDone, "4C"),
        S(DisevCall.EndFailed, "4D"),
        S(DisevCall.EndUnhandled, "4E"),
        S(DisevCall.NextStep, "06 4D"),
        S(DisevCall.EndEventCompletely, "04 4D"),
        S(DisevCall.NextStepFF, "06 FF"),
        // 06 한 바이트 — 이야기 단계를 하나 올리고 대본은 이어 간다(0x00408B2F: 맥락 +4 = 1, +0x10 = 1).
        S(DisevCall.AdvanceStep, "06"),
        // 58 [n] — 이야기 단계를 n+1 건너뛰고 끝낸다(0x0040BE5C). 의뢰를 거절하거나 기한을 넘기면 납품 장면을 뛰어넘는다.
        S(DisevCall.SkipSteps, "58 u8", "Skip"),
        // 04 한 바이트 — 이야기 책을 닫는다(0x004089EC: 맥락 +4 = 2 → 진행 카운터 −1). 대본은 이어 간다.
        S(DisevCall.CloseStory, "04"),
        S(DisevCall.End, "FF"),
    ];

    /// <summary>
    /// 조건식. <c>Inverse</c> 는 「이 조건이 거짓」을 뜻하는 이름이다 — 분기는 거짓일 때 뛰므로
    /// <c>43 [이 조건]</c> 을 <c>GotoIf Inverse</c> 로 적는다(읽기 좋으라고).
    /// </summary>
    private static readonly Spec[] Conditions =
    [
        C(DisevCall.Result, DisevCall.ResultFalse, "45"),
        C(DisevCall.ResultFalse, DisevCall.Result, "47"),
        C(DisevCall.LastConditionFalse, DisevCall.LastCondition, "4B"),
        C(DisevCall.NoAide, DisevCall.HasAide, "56"),
        C(DisevCall.ChoiceIs, DisevCall.ChoiceIsNot, "11 0A u8", "Value"),
        C(DisevCall.HintInactive, DisevCall.HintActive, "12 0E u16", "Hint"),
        C(DisevCall.HintActive, DisevCall.HintInactive, "0F 0E u16", "Hint"),
        C(DisevCall.LacksItem, DisevCall.HasItem, "12 05 u16", "Item"),
        C(DisevCall.HasItem, DisevCall.LacksItem, "0F 05 u16", "Item"),
        C(DisevCall.NotDiscovered, DisevCall.Discovered, "3A 0B u16", "Discovery"),
        C(DisevCall.Discovered, DisevCall.NotDiscovered, "02 0B u16", "Discovery"),
        C(DisevCall.DiscoveryDone, null, "1B 0B u16", "Discovery"),
        C(DisevCall.DiscoveryNotDone, null, "5E 0B u16", "Discovery"),
        C(DisevCall.YearAtLeast, DisevCall.YearBefore, "1B 16 u16", "Year"),
        C(DisevCall.YearAtMost, DisevCall.YearAfter, "39 16 u16", "Year"),
        C(DisevCall.YearIs, null, "1C 16 u16", "Year"),
        C(DisevCall.YearBetween, DisevCall.YearOutside, "36 16 u16 16 u16", "From", "To"),
        C(DisevCall.YearMonthIs, null, "1B 17 u8 16 u16", "Month", "Year"),
        C(DisevCall.InNation, null, "17 00 u16", "Nation"),
        C(DisevCall.InCity, DisevCall.NotInCity, "17 08 u16", "City"),
        C(DisevCall.InBuilding, null, "17 10 u16", "Building"),
        // 41 08 · 41 10 — 그 도시·건물이 <b>아니면</b> 참(0x00407C63). 건물은 건물에 들어선 사건일 때만 본다.
        C(DisevCall.NotInCity, DisevCall.InCity, "41 08 u16", "City"),
        C(DisevCall.NotInBuilding, DisevCall.InBuilding, "41 10 u16", "Building"),
        // 42 10 [건물] 21 [명령] — 건물 차림표에서 그 명령을 고른 사건(맥락 갈래 4, 0x004A248C)일 때 참(0x00407D31).
        C(DisevCall.BuildingCommand, null, "42 10 u16 21 u16", "Building", "Command"),
        // 70 10 [번호] — 원본에 없는 꼴. 엔진이 마을 사람 대사를 내기 직전 올린 대사 사건(갈래 6)이 그 번호면 참(TownLines).
        C(DisevCall.SpeechIs, null, "70 10 u16", "Line"),
        // 73 0B [발견물] — 원본에 없는 꼴. 그 발견물이 열려 있으면(계약 · 처음부터 · 대본) 참.
        C(DisevCall.DiscoveryOpenIs, null, "73 0B u16", "Discovery"),
        // 74 15 · 75 15 [교역품] — 원본에 없는 꼴. 그 교역품의 판매 깃발(0x0058BAB0, 01 15 가 켠다)이 서 있으면 · 없으면 참.
        C(DisevCall.GoodsOnSale, DisevCall.GoodsNotOnSale, "74 15 u16", "Goods"),
        C(DisevCall.GoodsNotOnSale, DisevCall.GoodsOnSale, "75 15 u16", "Goods"),
        // 65 — 후원자 건물을 나서는 사건(맥락 갈래 5, 0x0044E72F)일 때 참(0x00407E7C).
        C(DisevCall.SponsorVisitEnded, null, "65"),
        // 59 — 함대에 배가 한 척이라도 있으면 참(0x00407DA9 → 0x00473CD0 이 여덟 자리를 훑는다).
        C(DisevCall.HasFleet, null, "59"),
        // 79 — 원본에 없는 꼴. 함대에 배가 한 척도 없으면 참(59 의 반대). 시나리오가 배 없이 항구에 든 것을 본다 —
        // 선원 0 으로 가리면 배를 사고 아직 선원을 안 태운 때도 걸렸다.
        C(DisevCall.NoFleet, null, "79"),
        // 7C — 원본에 없는 꼴. 도시에 들어선 사건(갈래 1)일 때 참 — 17 08 은 그 도시 건물에 들 때 · 대사 사건에도 참이라
        // 사람이 지은 퀘스트(UserQuests)의 「도시에 들어설 때」 단계가 이것으로 들어선 때만 걸린다.
        C(DisevCall.EnteredCity, null, "7C"),
        C(DisevCall.InCulture, null, "17 19 u16", "Culture"),
        C(DisevCall.PersonUnmet, DisevCall.PersonMet, "37 0D u16", "Person"),
        C(DisevCall.SponsorActive, DisevCall.SponsorInactive, "37 12 u16", "Sponsor"),
        C(DisevCall.CityNationCheck, DisevCall.CityNationIs, "28 00 u16 08 u16", "Nation", "City"),
        // 27·28 00 / 08 / 10 — 도시 레코드를 보는 짝(0x004078E0 · 0x004079AE). 27 이 「그렇다」, 28 이 「아니다」.
        //   00 [나라] 08 [도시]   도시 나라(+0x00) == 나라
        //   08 [도시]             도시가 서 있다(+0x04 비트 4 가 꺼짐)
        //   10 [비트] 08 [도시]   건물 낱말(+0x1C)의 그 비트가 켜짐
        // 개인 이야기(ECQ·EEX 6 · EDG 9 · PCQ 11 · PEX 10·13 · PDG 13 · 이야기1 13)가 문으로 쓴다.
        C(DisevCall.CityNationIs, DisevCall.CityNationCheck, "27 00 u16 08 u16", "Nation", "City"),
        C(DisevCall.CityStanding, DisevCall.CityGone, "27 08 u16", "City"),
        C(DisevCall.CityGone, DisevCall.CityStanding, "28 08 u16", "City"),
        C(DisevCall.BuildingStanding, DisevCall.BuildingGone, "27 10 u16 08 u16", "Building", "City"),
        C(DisevCall.BuildingGone, DisevCall.BuildingStanding, "28 10 u16 08 u16", "Building", "City"),
        // 5F · 60 — 도시 밖(제독 vt+0x2C == −1)이고 바다(0x005B61B4 == 0)면 5F, 뭍이면 60(0x00407E38 · 0x00407E5A).
        // 도시를 나선 사건(갈래 2)에서 쓴다 — 출항하자마자 붙는 해적·함대, 성문을 나서자마자 쫓아오는 병사.
        C(DisevCall.LeftCityBySea, null, "5F"),
        C(DisevCall.LeftCityOnLand, null, "60"),
        C(DisevCall.Story0, DisevCall.NotStory0, "6D"),
        C(DisevCall.Story1, DisevCall.NotStory1, "6E"),
        C(DisevCall.Unknown0015, null, "00 15 u16", "Value"),
        C(DisevCall.NoContract, null, "5A"),
        C(DisevCall.Or, null, "50"),
        // 조건 덩이의 2E 1A 는 비교가 아니라 확률이다 — 비교보다 먼저 맞춘다.
        C(DisevCall.RandomChance, null, "2E 1A u32 1A u32", "Denominator", "Success"),
        C(DisevCall.GreaterThan, DisevCall.LessOrEqual, "2A expr expr", "A", "B"),
        C(DisevCall.GreaterOrEqual, DisevCall.LessThan, "2B expr expr", "A", "B"),
        C(DisevCall.LessThan, DisevCall.GreaterOrEqual, "2C expr expr", "A", "B"),
        C(DisevCall.LessOrEqual, DisevCall.GreaterThan, "2D expr expr", "A", "B"),
        C(DisevCall.EqualTo, DisevCall.NotEqualTo, "2E expr expr", "A", "B"),
    ];

    /// <summary>분기 한 줄을 푼 것.</summary>
    /// <param name="If">참이면 조건이 참일 때(GotoIf), 거짓이면 거짓일 때(GotoUnless) 뛴다.</param>
    public readonly record struct Branch(bool If, DisevCall Condition, JsonObject Args);

    // ── 읽기 ────────────────────────────────────────────────

    /// <summary>명령 한 줄(점프 없는)을 호출로 푼다. 되짜서 같은 바이트가 아니면 null.</summary>
    public static (DisevCall Call, JsonObject Args, string OpCode)? Decode(byte[] raw)
    {
        foreach (var spec in Commands.Concat(Conditions))
            if (Match(spec, raw) is { } args && Build(spec, args) is { } back && back.AsSpan().SequenceEqual(raw))
                return (spec.Call, args, OpCodeOf(spec));
        return null;
    }

    /// <summary>
    /// 분기 <c>43 [조건식] [u16]</c> 의 조건식(점프값 뗀 머리 뒤)을 푼다. 거꾸로 이름이 있으면 <c>If</c> 로 낸다.
    /// </summary>
    public static (Branch Branch, string OpCode)? DecodeBranch(byte[] head)
    {
        if (head.Length < 2 || head[0] != 0x43) return null;
        var condition = head[1..];
        foreach (var spec in Conditions)
        {
            if (Match(spec, condition) is not { } args || Build(spec, args) is not { } back ||
                !back.AsSpan().SequenceEqual(condition)) continue;
            var branch = spec.Inverse is { } inverse
                ? new Branch(true, inverse, args)
                : new Branch(false, spec.Call, args);
            return (branch, "43 " + OpCodeOf(spec));
        }
        return null;
    }

    /// <summary>
    /// 분기 머리(<c>43 [조건식]</c>, 점프값 뗀 것)의 조건식을 <b>원문 이름 그대로</b> 푼다 — 러너가 부르고, 거짓이면 뛴다.
    /// </summary>
    public static (DisevCall Call, JsonObject Args)? ConditionOf(byte[] head)
    {
        if (head.Length < 2 || head[0] != 0x43) return null;
        var condition = head[1..];
        foreach (var spec in Conditions)
            if (Match(spec, condition) is { } args && Build(spec, args) is { } back && back.AsSpan().SequenceEqual(condition))
                return (spec.Call, args);
        return null;
    }

    private static string OpCodeOf(Spec spec) =>
        string.Join(" ", spec.Tokens.TakeWhile(IsFixed));

    private static bool IsFixed(string token) => token.Length == 2 && Uri.IsHexDigit(token[0]) && Uri.IsHexDigit(token[1]);

    /// <summary>꼴에 바이트를 맞춰 인자를 뽑는다. 끝까지 딱 맞지 않으면 null.</summary>
    private static JsonObject? Match(Spec spec, byte[] raw)
    {
        var args = new JsonObject();
        int at = 0, name = 0;
        foreach (string token in spec.Tokens)
        {
            if (IsFixed(token))
            {
                if (at >= raw.Length || raw[at] != Convert.ToByte(token, 16)) return null;
                at++;
                continue;
            }

            switch (token)
            {
                case "u8":
                    if (at + 1 > raw.Length) return null;
                    args[spec.Names[name++]] = raw[at];
                    at += 1;
                    break;
                case "u16":
                    if (at + 2 > raw.Length) return null;
                    AddNumber(args, spec.Names[name++], BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(at)));
                    at += 2;
                    break;
                case "u32":
                    if (at + 4 > raw.Length) return null;
                    args[spec.Names[name++]] = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(at));
                    at += 4;
                    break;
                case "expr":
                    if (ReadExpr(raw, ref at) is not { } expr) return null;
                    args[spec.Names[name++]] = expr;
                    break;
                case "say":
                case "str":
                {
                    int term = Array.IndexOf(raw, (byte)0, at);
                    if (term < 0) return null;
                    var text = raw.AsSpan(at, term - at);
                    if (token == "say")
                    {
                        int tag = FindSpeaker(text);
                        if (tag >= 0)
                        {
                            // 인물·후원자는 <b>번호</b>로 적는다 — 우리가 구운 것은 이미 번호 태그(#213 · $5)고,
                            // 원본 CDS 의 이름 글자는 여기서 한 번 표에 대 번호로 바꾼다. 부관·시설 같은 자리 화자만 이름이다.
                            var head = text[..tag];
                            string key = Convert.ToHexString(head);
                            // 얼굴 태그(@m123|이름) — 원본에 없는 꼴, 커스텀 발견물 · 추가 퀘스트의 화자 초상화.
                            if (DisevScript.TrySpeakerFace(head, out bool female, out int face, out string? faceName))
                            {
                                args["Face"] = face;
                                args["Female"] = female;
                                if (faceName != null) args["Name"] = faceName;
                            }
                            else if (DisevScript.TrySpeakerId(head, out bool sponsor, out int id)
                                || DisevScript.TryResolveSpeaker(head, out sponsor, out id))
                                args[sponsor ? "Sponsor" : "Person"] = id;
                            else if (DisevScript.SpeakerNames.TryGetValue(key, out var who)) args["Speaker"] = who;
                            else args["SpeakerTag"] = DisevScript.Hex(head);
                            text = text[(tag + 2)..];
                        }
                        args["Text"] = BodyOf(text);
                    }
                    else
                    {
                        args[spec.Names[name++]] = BodyOf(text);
                    }
                    at = term + 1;
                    break;
                }
                default:
                    return null;
            }
        }
        return at == raw.Length ? args : null;
    }

    /// <summary>상태값 번호 인자에는 읽기용 이름을 곁들인다(읽을 때 안 본다).</summary>
    private static void AddNumber(JsonObject args, string name, int value)
    {
        args[name] = value;
        if (name == "Stat" && DisevScript.StatNames.TryGetValue(value, out var stat)) args["StatName"] = stat;
    }

    /// <summary>화자 태그 끝(<c>81 46</c>) 자리. 없으면 −1. 앞 40바이트 안에서만 찾는다.</summary>
    private static int FindSpeaker(ReadOnlySpan<byte> text)
    {
        int look = Math.Min(text.Length, 40);
        for (int i = 0; i + 1 < look; i++)
            if (text[i] == 0x81 && text[i + 1] == 0x46) return i;
        return -1;
    }

    /// <summary>글 — 무손실로 풀고 전각 사이띄개만 반각으로(되짤 때 도로 올린다).</summary>
    private static string BodyOf(ReadOnlySpan<byte> text)
    {
        var (_, body) = DisevScript.DecodeDialogue(text, normalize: false);
        // DecodeDialogue 는 앞 40바이트에서 화자를 또 찾는다 — 글에 81 46 이 있으면 되짠 바이트가 달라져 Raw 로 떨어진다.
        return body.Replace('　', ' ');
    }

    /// <summary>값 식 하나(<c>0x00406D30</c>).</summary>
    private static JsonObject? ReadExpr(byte[] raw, ref int at)
    {
        if (at >= raw.Length) return null;
        byte form = raw[at];
        int need = form switch { 0x00 or 0x1C => 3, 0x14 or 0x1A => 5, 0x20 => 9, 0x08 => 6, _ => -1 };
        if (need < 0 || at + need > raw.Length) return null;

        var span = raw.AsSpan(at + 1);
        JsonObject? expr = form switch
        {
            0x1A => new JsonObject { ["Const"] = BinaryPrimitives.ReadUInt32LittleEndian(span) },
            0x14 => new JsonObject { ["Const"] = BinaryPrimitives.ReadUInt32LittleEndian(span), ["Form"] = "14" },
            0x00 => new JsonObject { ["Const"] = BinaryPrimitives.ReadUInt16LittleEndian(span), ["Form"] = "u16" },
            0x1C => StatExpr(BinaryPrimitives.ReadUInt16LittleEndian(span)),
            0x20 => new JsonObject
            {
                ["Random"] = new JsonObject
                {
                    ["From"] = BinaryPrimitives.ReadUInt32LittleEndian(span[4..]),
                    ["Width"] = BinaryPrimitives.ReadUInt32LittleEndian(span),
                },
            },
            0x08 when span[2] == 0x15 => new JsonObject
            {
                ["Cargo"] = new JsonObject
                {
                    ["City"] = BinaryPrimitives.ReadUInt16LittleEndian(span),
                    ["Goods"] = BinaryPrimitives.ReadUInt16LittleEndian(span[3..]),
                },
            },
            _ => null,
        };
        if (expr == null) return null;
        at += need;
        return expr;
    }

    private static JsonObject StatExpr(int stat)
    {
        var expr = new JsonObject { ["Stat"] = stat };
        if (DisevScript.StatNames.TryGetValue(stat, out var name)) expr["Name"] = name;
        // 성격 칸은 값이 0·1·2 하나라 무슨 낱말인지 곁들인다.
        if (DisevScript.TraitWordsOf(stat) is { } words) expr["Values"] = $"0 {words.Low} · 1 보통 · 2 {words.High}";
        return expr;
    }

    // ── 짓기 ────────────────────────────────────────────────

    /// <summary>호출 한 줄을 바이트로. 모르는 호출이거나 인자가 모자라면 null 이고 까닭은 <paramref name="error"/>.</summary>
    public static byte[]? Encode(DisevCall call, JsonObject? args, out string error)
    {
        error = "";
        args ??= [];
        if (call == DisevCall.Raw)
        {
            if (args["Bytes"]?.GetValue<string>() is { } hex && DisevScript.ParseHex(hex) is { } bytes) return bytes;
            error = "Raw 에는 Args.Bytes(16진)가 있어야 합니다";
            return null;
        }

        var spec = Commands.Concat(Conditions).FirstOrDefault(s => s.Call == call);
        if (spec == null)
        {
            error = $"짓는 꼴을 모르는 호출입니다: {call}";
            return null;
        }
        var built = Build(spec, args, out error);
        return built;
    }

    /// <summary>분기 머리(<c>43 [조건식]</c>, 점프값 없음)를 짓는다.</summary>
    public static byte[]? EncodeBranch(bool jumpIf, DisevCall condition, JsonObject? args, out string error)
    {
        error = "";
        args ??= [];
        var spec = jumpIf
            ? Conditions.FirstOrDefault(s => s.Inverse == condition)
            : Conditions.FirstOrDefault(s => s.Call == condition);
        if (spec == null)
        {
            error = jumpIf ? $"GotoIf 로 쓸 수 없는 조건식입니다: {condition}" : $"조건식이 아닙니다: {condition}";
            return null;
        }
        if (Build(spec, args, out error) is not { } body) return null;
        return [0x43, .. body];
    }

    private static byte[]? Build(Spec spec, JsonObject args) => Build(spec, args, out _);

    private static byte[]? Build(Spec spec, JsonObject args, out string error)
    {
        error = "";
        var output = new List<byte>();
        int name = 0;

        long Number(string key)
        {
            var node = args[key];
            if (node == null) throw new KeyNotFoundException($"{spec.Call}: 인자 {key} 가 없습니다");
            return AsLong(node);
        }

        try
        {
            foreach (string token in spec.Tokens)
            {
                if (IsFixed(token))
                {
                    output.Add(Convert.ToByte(token, 16));
                    continue;
                }

                switch (token)
                {
                    case "u8":
                        output.Add((byte)Number(spec.Names[name++]));
                        break;
                    case "u16":
                    {
                        long v = Number(spec.Names[name++]);
                        output.Add((byte)v);
                        output.Add((byte)(v >> 8));
                        break;
                    }
                    case "u32":
                        AddU32(output, Number(spec.Names[name++]));
                        break;
                    case "expr":
                    {
                        string key = spec.Names[name++];
                        if (args[key] is not JsonObject expr || WriteExpr(output, expr) is { Length: > 0 } why)
                        {
                            error = $"{spec.Call}: 값 식 {key} 를 못 읽었습니다";
                            return null;
                        }
                        break;
                    }
                    case "say":
                    {
                        byte[] tag = [];
                        if (args["Face"] is { } face)
                            tag = DisevScript.SpeakerFaceTagOf(args["Female"]?.GetValue<bool>() == true, face.GetValue<int>(),
                                                               args["Name"]?.GetValue<string>());
                        else if (args["Person"] is { } person)
                            tag = DisevScript.SpeakerTagOf(false, person.GetValue<int>());
                        else if (args["Sponsor"] is { } sponsor)
                            tag = DisevScript.SpeakerTagOf(true, sponsor.GetValue<int>());
                        else if (args["Speaker"]?.GetValue<string>() is { } who)
                        {
                            if (DisevTree.SpeakerTagOf(who) is not { } known)
                            {
                                error = $"화자를 모릅니다: {who}";
                                return null;
                            }
                            tag = known;
                        }
                        else if (args["SpeakerTag"]?.GetValue<string>() is { } hex)
                        {
                            tag = DisevScript.ParseHex(hex) ?? [];
                        }
                        string text = args["Text"]?.GetValue<string>() ?? "";
                        output.AddRange(DisevForm.BuildDialogue(null, tag, text).AsSpan(1).ToArray());
                        break;
                    }
                    case "str":
                    {
                        string text = args[spec.Names[name++]]?.GetValue<string>() ?? "";
                        output.AddRange(DisevForm.BuildDialogue(null, [], text).AsSpan(1).ToArray());
                        break;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            error = ex.Message;
            return null;
        }
        return output.ToArray();
    }

    /// <summary>수 칸 — 지은 JsonValue(uint 따위)와 읽은 JsonElement 를 가리지 않고 받는다.</summary>
    private static long AsLong(JsonNode node) => long.Parse(node.ToJsonString());

    private static void AddU32(List<byte> output, long v)
    {
        output.Add((byte)v);
        output.Add((byte)(v >> 8));
        output.Add((byte)(v >> 16));
        output.Add((byte)(v >> 24));
    }

    /// <summary>값 식을 짓는다. 못 지으면 까닭 글, 지었으면 빈 글.</summary>
    private static string WriteExpr(List<byte> output, JsonObject expr)
    {
        if (expr["Const"] is { } constant)
        {
            long v = AsLong(constant);
            switch (expr["Form"]?.GetValue<string>())
            {
                case "u16":
                    output.AddRange([0x00, (byte)v, (byte)(v >> 8)]);
                    return "";
                case "14":
                    output.Add(0x14);
                    AddU32(output, v);
                    return "";
                default:
                    output.Add(0x1A);
                    AddU32(output, v);
                    return "";
            }
        }
        if (expr["Stat"] is { } stat)
        {
            long v = AsLong(stat);
            output.AddRange([0x1C, (byte)v, (byte)(v >> 8)]);
            return "";
        }
        if (expr["Random"] is JsonObject random)
        {
            output.Add(0x20);
            AddU32(output, random["Width"] is { } width ? AsLong(width) : 0);
            AddU32(output, random["From"] is { } from ? AsLong(from) : 0);
            return "";
        }
        if (expr["Cargo"] is JsonObject cargo)
        {
            long city = cargo["City"] is { } c ? AsLong(c) : 0, goods = cargo["Goods"] is { } g ? AsLong(g) : 0;
            output.AddRange([0x08, (byte)city, (byte)(city >> 8), 0x15, (byte)goods, (byte)(goods >> 8)]);
            return "";
        }
        return "모르는 값 식";
    }
}
