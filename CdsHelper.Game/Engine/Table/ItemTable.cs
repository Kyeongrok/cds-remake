using System.Text.Json.Serialization;

namespace CdsHelper.Game.Local.Helpers;

/// <summary>
/// CDS_95.EXE 안의 아이템 표 286개 — 이름·그림번호·정가·효과·분류.
/// </summary>
/// <remarks>
/// <code>
///   표 VA 0x004FD558 (파일오프셋 0x0FBB58), 28바이트 x 286 (색인 = 아이템 번호)
///   +0x00  이름 ptr("바스타드소드")   +0x04  그림번호(-1 = 없음, 0~205)
///   +0x08  살 때 정가(12000)        +0x0C  팔 때 정가(6000)
///   +0x10  효과(48)                 +0x14  분류(0~8)
///   +0x18  걸린 힌트(-1 = 없음) — 로제타석·사자의 서 같은 고문서 아홉 개만 있다(0x00465800)
/// </code>
/// 자리는 cds95-mod 의 <c>CharacterUtilKR/src/itemdb.h</c> 가 밝힌 것이다. 값·효과가
/// <c>item.json</c> 과 맞는 것을 대조해 확인했다(286 중 값 271개·효과 전부).
///
/// <b>그림번호는 아이템 번호와 1:1 이 아니다.</b> 99개는 그림이 없고(-1), 한 그림을 여럿이
/// 나눠 쓰기도 한다(58번은 아이템 12개). 그림은 반드시 <see cref="Record.Pic"/> 으로 찾는다.
///
/// <c>item.json</c> 과 겹치지만 이쪽이 원본이다 — 이름 띄어쓰기가 몇 개 다르고("수수경단"
/// 대 "수수 경단"), 값도 15개가 어긋난다. 시장 값은 이 표를 쓴다.
/// </remarks>
public sealed class ItemTable
{
    /// <summary>적어 둘 파일 이름(<c>exe-tables\items.json</c>).</summary>
    private const string CacheName = "아이템표";

    private const int TableVa = 0x004FD558;
    private const int RowSize = 28;

    /// <summary>아이템 수.</summary>
    public const int Count = 286;

    /// <summary>그림 번호의 최대값. <c>asset/item/item-206.png</c> 까지 있다.</summary>
    /// <remarks>
    /// 원본 ITEM.CDS 는 0~205 다. <b>206 은 덧붙인 그림</b> — 「사자의 서」 전용(지중해의 유혹어와 나눠 쓰던 053 대신).
    /// asset/item 에만 있고 ITEM.CDS 에는 없다. 모드 「향상된 아이템 이미지」를 켰을 때만 쓴다(<see cref="EnhancedPics"/>).
    /// </remarks>
    public const int MaxPic = 206;

    /// <summary>분류 이름. 표의 <c>+0x14</c> 가 이 차례를 가리킨다.</summary>
    public static readonly string[] CategoryNames =
    [
        "발명품", "선물·보석", "항해도구", "무기", "방어구",
        "교역품·미술품", "조각상", "서적·유물", "동물",
    ];

    /// <summary>
    /// <b>화면에 보이는 분류</b> — 원본 분류 「교역품·미술품」(5)을 교역품 · 미술품 · 지도로, 「서적·유물」(7)을 서적 · 유물로
    /// 나눈 열두 가지(요청).
    /// </summary>
    /// <remarks>
    /// 게임 셈은 원본 분류 번호(<see cref="Record.Category"/>)를 그대로 본다 — 보고 때 후원자가 돌려주는 책(분류 7,
    /// <c>0x004113F5</c>) · 자택 사진 사건(분류 7, <c>0x0046044A</c>)이 그렇다. 그래서 번호는 건드리지 않고 이름만 나눈다.
    /// 원본 아이템은 <see cref="TradeGoodsIds"/> · <see cref="MapIds"/> · <see cref="RelicIds"/> 로, 사람이 지은 아이템은
    /// 제 <see cref="Record.Sub"/> 로 가른다.
    /// </remarks>
    public static readonly string[] ShownCategories =
    [
        "발명품", "선물·보석", "항해도구", "무기", "방어구",
        "교역품", "미술품", "지도", "조각상", "서적", "유물", "동물",
    ];

    /// <summary>
    /// 분류 5 의 갈래(<see cref="Record.Sub"/>) — 교역품 · 미술품 · 지도 · 유물. 유물은 화면에서 분류 7 의 유물과 한 칸에 든다
    /// (투탄카멘의 마스크처럼 원본이 교역품·미술품에 넣은 유물). 셈은 분류 5 그대로라 보고 때 후원자가 돌려주지 않는다.
    /// </summary>
    public const int SubTrade = 0, SubArt = 1, SubMap = 2, SubArtifact = 3;

    /// <summary>분류 7 의 갈래(<see cref="Record.Sub"/>) — 서적 · 유물.</summary>
    public const int SubBook = 0, SubRelic = 1;

    /// <summary>분류 5(교역품·미술품) 가운데 <b>교역품</b>인 원본 아이템 — 식물 · 씨앗 · 향수 · 직물 · 약재 · 어음.</summary>
    public static readonly HashSet<int> TradeGoodsIds =
    [
        133, 134, 135, 136, 137, 158, 159, 161, 162, 163, 164,
        186, 187, 188, 189, 190, 191, 192, 193, 194, 195, 196, 197,
        199, 200, 201, 202, 203, 204, 211, 212,
    ];

    /// <summary>분류 5 가운데 <b>지도</b>인 원본 아이템 — 아프리카 남단의 지도부터 북쪽 해협해도까지 열두 장.</summary>
    public static readonly HashSet<int> MapIds = [172, 173, 174, 175, 176, 177, 178, 179, 180, 181, 182, 183];

    /// <summary>분류 5 가운데 화면에 <b>유물</b>로 보이는 원본 아이템 — 투탄카멘의 마스크(요청).</summary>
    public static readonly HashSet<int> ArtifactIds = [82];

    /// <summary>분류 7(서적·유물) 가운데 <b>유물</b>인 원본 아이템 — 로제타석 · 슈메르의 점토판 · 잉카의 키프. 나머지는 서적이다.</summary>
    public static readonly HashSet<int> RelicIds = [83, 112, 126];

    /// <summary>원본 아이템의 갈래 — 분류 5 는 교역품 · 지도 표에 없으면 미술품, 분류 7 은 유물 표에 있으면 유물.</summary>
    public static int OriginalSub(int id, int category) => category switch
    {
        5 => MapIds.Contains(id) ? SubMap : TradeGoodsIds.Contains(id) ? SubTrade : ArtifactIds.Contains(id) ? SubArtifact : SubArt,
        7 => RelicIds.Contains(id) ? SubRelic : SubBook,
        _ => 0,
    };

    /// <summary>원본 분류와 갈래로 화면 분류 차례(<see cref="ShownCategories"/>)를 낸다.</summary>
    public static int ShownIndex(int category, int sub) => category switch
    {
        >= 0 and < 5 => category,
        5 => sub switch { SubArt => 6, SubMap => 7, SubArtifact => 10, _ => 5 },
        6 => 8,
        7 => sub == SubRelic ? 10 : 9,
        8 => 11,
        _ => -1,
    };

    /// <summary>화면 분류 차례에서 원본 분류 번호와 갈래로 되돌린다.</summary>
    public static (int Category, int Sub) FromShown(int shown) => shown switch
    {
        >= 0 and < 5 => (shown, 0),
        5 => (5, SubTrade),
        6 => (5, SubArt),
        7 => (5, SubMap),
        8 => (6, 0),
        9 => (7, SubBook),
        10 => (7, SubRelic),
        11 => (8, 0),
        _ => (0, 0),
    };

    /// <summary>무기 · 방어구 분류(<see cref="CategoryNames"/> 의 차례).</summary>
    public const int WeaponCategory = 3, ArmorCategory = 4;

    /// <summary>판이 다른 EXE 를 잘못 읽지 않으려고 대 보는 줄.</summary>
    private const int ProbeId = 42;
    private const string ProbeName = "바스타드소드";

    /// <summary>아이템 한 개.</summary>
    /// <param name="Pic">그림 번호. 없으면 -1.</param>
    /// <param name="BuyList">살 때 정가. 시세를 먹이기 전 값이다.</param>
    /// <param name="SellList">팔 때 정가.</param>
    /// <param name="Effect">효과. 아이템 창 오른쪽 위에 뜨는 수다.</param>
    /// <param name="Category">분류 번호(0~8). 이름은 <see cref="CategoryNames"/>.</param>
    /// <param name="Hint">
    /// 걸린 힌트 번호. 없으면 -1. 소지품 정보에서 이 아이템을 보면 그 힌트를 읽어 볼 수 있다(<c>0x0046E8D2</c>).
    /// </param>
    /// <remarks>
    /// 레코드 <b>구조체</b>는 빈 생성자가 늘 있어서, 적어 둔 JSON 을 되읽을 때 어느 것을 쓸지
    /// 일러 주지 않으면 값이 전부 0 으로 들어온다.
    /// </remarks>
    [method: JsonConstructor]
    public readonly record struct Record(
        int Id, string Name, int Pic, int BuyList, int SellList, int Effect, int Category, int Hint = -1, int Sub = 0)
    {
        /// <summary>
        /// 화면 분류 차례(<see cref="ShownCategories"/>). 사람이 지은 아이템은 제 <see cref="Sub"/> 를, 원본 · 더한 아이템은
        /// <see cref="OriginalSub"/> 를 본다.
        /// </summary>
        [JsonIgnore]
        public int Shown => ShownIndex(Category, Id >= UserItems.NumberBase ? Sub : OriginalSub(Id, Category));

        /// <summary>그림이 있는지 — 사람이 지은 아이템(<see cref="UserItems"/>)은 그림 번호가 제 아이템 번호다.</summary>
        [JsonIgnore] public bool HasPic => Pic >= 0 && Pic <= MaxPic || UserItems.HasPicture(Pic);

        /// <summary>분류 이름. 모르는 번호면 빈 문자열.</summary>
        /// <remarks>
        /// 분류 0 은 다 빈치 발명품 셋(0~2) 말고도 수수 경단(3) · 이디스의 방패(4)가 같이 들어 있다 — 효과 칸이 제 번호인 특수품 묶음이다.
        /// 그 둘은 이름만 식품 · 방어구로 보인다(제보). 분류 번호는 그대로라 장비 · 결투 셈은 바뀌지 않는다.
        /// </remarks>
        [JsonIgnore]
        public string CategoryName => (Category, Id) switch
        {
            (0, 3) => "식품",
            (0, 4) => "방어구",
            _ => Shown >= 0 ? ShownCategories[Shown] : "",
        };
    }

    /// <summary>알맹이 모양 판. 힌트 칸(<see cref="Record.Hint"/>)을 더하면서 2 로 올렸다.</summary>
    private const int SnapshotVersion = 2;

    /// <summary>JSON 으로 적어 두는 알맹이.</summary>
    internal sealed record Snapshot(Record[] Items);

    private readonly Record[] _items;

    /// <summary>
    /// 원본 286개 뒤에 <b>더해 넣은 아이템</b>(<c>exe-tables/items-added.json</c>, 표 이름 「아이템-더한것」) — 원본에 없는
    /// 증거품 같은 것이다(카바 신전의 쿠란). 번호는 286 부터 빈틈없이 잇는다. 설명도 같은 파일에 있다(<see cref="ItemDescriptions"/>).
    /// </summary>
    internal const string AddedName = "아이템-더한것";

    /// <summary>더한 아이템 한 줄 — 표의 칸에 설명을 붙였다.</summary>
    internal sealed record Added(int Id, string Name, int Pic, int BuyList, int SellList, int Effect, int Category,
                                 int Hint = -1, string Description = "");

    /// <summary>더한 아이템 파일의 알맹이.</summary>
    internal sealed record AddedSnapshot(List<Added> Items);

    /// <summary>더한 아이템들 — 번호 차례로, 원본 뒤에 빈틈없이 이어지는 것만.</summary>
    internal static IEnumerable<Added> AddedItems()
    {
        int next = Count;
        foreach (var added in (TableCache.Read<AddedSnapshot>(AddedName)?.Data.Items ?? []).OrderBy(a => a.Id))
        {
            if (added.Id != next) break;
            next++;
            yield return added;
        }
    }

    // 이름은 표준 표기(<see cref="StandardText"/>)를 거친다 — 적어 둔 JSON 은 원본 그대로다.
    private ItemTable(Snapshot snapshot) =>
        _items = [.. snapshot.Items.Select(i => i with { Name = StandardText.Apply(i.Name) }),
                  .. snapshot.Items.Length == Count
                      ? AddedItems().Select(a => new Record(a.Id, StandardText.Apply(a.Name), a.Pic, a.BuyList, a.SellList,
                                                            a.Effect, a.Category, a.Hint))
                      : []];

    /// <summary>왜 못 읽었는지. 잘 열렸으면 빈 문자열.</summary>
    public static string LastError { get; private set; } = "";

    /// <summary>
    /// 모드 「향상된 아이템 이미지」가 갈아 끼우는 그림 — 아이템 번호 → 덧붙인 그림 번호(asset/item 에만 있다).
    /// 적어 둔 표는 원본 그림 번호 그대로이고, 모드를 켰을 때만 보일 때 바꾼다.
    /// </summary>
    private static readonly Dictionary<int, int> EnhancedPics = new()
    {
        [110] = 206,   // 사자의 서 — 원본은 053(책)을 지중해의 유혹어 1~8 과 나눠 쓴다
    };

    /// <summary>모드를 켰으면 덧붙인 그림 번호로 바꿔 낸다.</summary>
    private static Record Shown(Record r) =>
        Local.Settings.GameSettings.EnhancedItemArt && EnhancedPics.TryGetValue(r.Id, out int pic) ? r with { Pic = pic } : r;

    /// <summary>
    /// 아이템 전부. 앱에 실린 것은 색인이 곧 아이템 번호이고, 그 뒤에 사람이 지은 아이템(<see cref="UserItems"/>, 1000~)이
    /// 번호 차례로 붙는다 — 그것들은 색인과 번호가 다르니 <see cref="Record.Id"/> 를 본다.
    /// </summary>
    public IReadOnlyList<Record> Items =>
        [.. Local.Settings.GameSettings.EnhancedItemArt ? _items.Select(Shown) : _items, .. UserItems.Records];

    /// <summary>그 아이템. 앱에 실린 범위 밖이면 사람이 지은 아이템에서 찾고, 거기도 없으면 null.</summary>
    public Record? Find(int id) => id >= 0 && id < _items.Length ? Shown(_items[id]) : UserItems.Record(id);

    /// <summary>이름으로 찾는다 — 앱에 실린 것이 먼저다. 없으면 null.</summary>
    public Record? Find(string name)
    {
        foreach (var r in _items)
            if (r.Name == name) return Shown(r);
        return UserItems.Record(name);
    }

    /// <summary>
    /// 표를 연다. 적어 둔 JSON 이 있으면 그것을 읽고, 없거나 판이 갈렸으면 EXE 에서 읽어
    /// 적어 둔다. 둘 다 없을 때만 null 이다.
    /// </summary>
    public static ItemTable? Open(string gameDirectory)
    {
        var snapshot = ExeTable.Open<Snapshot>(CacheName, gameDirectory, ReadFromExe, out string error,
                                               SnapshotVersion);
        LastError = error;
        return snapshot == null ? null : new ItemTable(snapshot);
    }

    private static Snapshot? ReadFromExe(PeImage exe, out string error)
    {
        error = "";

        var items = new Record[Count];
        for (int id = 0; id < Count; id++)
        {
            int row = TableVa + id * RowSize;
            items[id] = new Record(
                id,
                exe.Text(exe.Word(row + 0x00)) ?? "",
                exe.Int(row + 0x04),
                exe.Int(row + 0x08),
                exe.Int(row + 0x0C),
                exe.Int(row + 0x10),
                exe.Int(row + 0x14),
                exe.Int(row + 0x18));
        }

        if (items[ProbeId].Name != ProbeName)
        {
            error = "아이템 표가 기대한 모양이 아닙니다(다른 판의 EXE 일 수 있습니다)";
            return null;
        }

        return new Snapshot(items);
    }
}
