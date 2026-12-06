using System.Text.Json.Serialization;

namespace CdsHelper.Game.Local.Helpers;

/// <summary>
/// CDS_95.EXE 안의 <b>여급 표</b> — 마을 술집에 서는 127명.
/// </summary>
/// <remarks>
/// <code>
///   표 VA 0x00517AF8, 127행 x 40바이트 (.rdata)
///   +0x00  이름 ptr("카를로타")      +0x04  얼굴 번호(FEMALE.CDS)
///   +0x08  등장년도 = 1495 - 값      +0x0C  별자리(0~11)
///   +0x10  혈액형(0 A · 1 B · 2 O · 3 AB)
///   +0x14  운명 얼굴 코드(0~30)      ← 궁합이 이 값 하나로 갈린다
///   +0x18  성격(0~7)                +0x1C  늘 4
///   +0x20  전수 언어 비트           +0x24  도시 번호
/// </code>
///
/// <b>궁합은 얼굴 코드다.</b> 원본은 <c>0x00465E70</c> 에서 이렇게 본다.
/// <code>
///   내 코드   = 0x0047CB10() = [0x005B60A0 + 8]     ; 주인공의 표시 얼굴 코드
///   그녀 코드 = [0x00517B0C + 번호 * 40]             ; 곧 이 표의 +0x14
///   같거나 ±1 이면 맞는다
/// </code>
/// 주인공 코드는 <b>서른여섯 살부터 16 을 더한다</b> — 초상화가 젊은 벌과 나이 든 벌로
/// 갈리고 그 사이가 16 이다. (이 두 가지는 <c>cds_save_editor</c> 의 여급 도감이 밝혀
/// 둔 것이고, 표 자리와 ±1 은 EXE 에서 되짚었다.)
///
/// 궁합이 맞으면 <b>첫 대화부터 말투가 다르고 친밀도가 50 오른다</b>(<c>0x00466730</c>).
/// 안 맞으면 3 이다 — 열일곱 배다.
/// </remarks>
public sealed class BarmaidTable
{
    /// <summary>적어 둘 파일 이름(<c>exe-tables\barmaids.json</c>).</summary>
    private const string CacheName = "여급표";

    private const int TableVa = 0x00517AF8;
    private const int RowSize = 40;

    /// <summary>여급 수.</summary>
    public const int Count = 127;

    /// <summary>
    /// 서른여섯 살부터 주인공 얼굴 코드에 더하는 값 — 원본 값이다.
    /// </summary>
    /// <remarks>
    /// 코드 공간의 짜임은 <see cref="FortuneCodes"/> 에 적어 두었다 — 0~15 가 젊은 제독,
    /// 16~31 이 그 중년 몫이라 <b>한 덩어리</b>다.
    /// </remarks>
    public const int AgedFaceStep = 16;

    /// <summary>그 나이부터 나이 든 얼굴로 친다.</summary>
    public const int AgedFrom = 36;

    /// <summary>궁합으로 쳐 주는 코드 차이.</summary>
    public const int DestinedGap = 1;

    /// <summary>등장년도를 내는 밑값 — <c>1495 - 표값</c> 이다.</summary>
    /// <remarks>
    /// 게임이 시작하는 1480 년 아래로는 안 내려간다. 127명 가운데 <b>한 명</b>만
    /// 편집기 도감과 한 해 어긋나는데(94번), 나머지 126명이 맞으니 그쪽 오기로 본다.
    /// </remarks>
    public const int YearBase = 1495, FirstYear = 1480;

    /// <summary>술집에 서는 나이(<c>0x004797D2</c> · <c>0x004797DB</c>) — 열다섯에 나와 마흔을 넘기면 물러난다.</summary>
    public const int WorkFrom = 15, WorkTo = 40;

    /// <summary><see cref="Barmaid.Age"/> 칸이 없던 JSON 의 값.</summary>
    public const int NoAge = int.MinValue;

    /// <summary>궁합이 맞을 때와 아닐 때 첫 대화가 올리는 친밀도(<c>0x00466768</c> · <c>0x0046679A</c>).</summary>
    public const int DestinedLike = 50, PlainLike = 3;

    /// <summary>친밀도의 위아래(<c>0x00478530</c> 이 0~100 으로 자른다).</summary>
    public const int MaxLiking = 100;

    /// <summary>판이 다른 EXE 를 잘못 읽지 않으려고 대 보는 줄 — 첫 사람.</summary>
    private const string Probe = "카를로타";

    /// <summary>성격 이름(<c>+0x18</c> 의 색인).</summary>
    /// <remarks>
    /// <c>0x004A2F10</c> 이 내주는 여덟 낱말 그대로다 — 성미 칸이 <b>2</b> 쪽일 때의 말이다.
    /// 표 밖이면 <c>0x0054C878</c> 「친절한」이다.
    /// </remarks>
    public static readonly string[] Personalities =
        ["당당한", "강인한", "의지가 강한", "용감한", "친절한", "로맨틱한", "섬세한", "견실한"];

    /// <summary>혈액형 이름(<c>+0x10</c> 의 색인).</summary>
    public static readonly string[] Bloods = ["A형", "B형", "O형", "AB형"];

    /// <summary>여급 한 사람.</summary>
    /// <param name="Face">FEMALE.CDS 의 얼굴 번호.</param>
    /// <param name="Fortune">운명 얼굴 코드 — 궁합이 이 값으로 갈린다.</param>
    /// <param name="Tongues">가르쳐 주는 언어 비트.</param>
    [method: JsonConstructor]
    /// <param name="Year">이 해부터 그 술집에 선다.</param>
    /// <param name="Age">
    /// 1480 년의 나이(표 <c>+0x08</c>, 음수면 아직 안 태어났다). 술집에 서는지가 이것으로 갈린다(<see cref="Works"/>).
    /// 이 칸이 없던 JSON 이면 <see cref="NoAge"/> 이고 <see cref="Year"/> 에서 어림한다.
    /// </param>
    /// <param name="Replaces">
    /// 뒤를 잇는 앞사람의 번호(원본에 없는 칸, 없으면 −1). 앞사람이 제독의 아내가 되거나 마을을 떠나 술집을 비우면, 제 나이와
    /// 상관없이 그해부터 대신 선다(<see cref="Working"/>) — 말라카의 루키아와 시티(요청).
    /// </param>
    public readonly record struct Barmaid(
        int Id, string Name, int City, int Face, int Zodiac, int Blood,
        int Fortune, int Personality, int Tongues, int Year, int Age = NoAge, int Body = -1,
        int Replaces = -1)
    {
        /// <summary>그해의 나이(<c>0x00479770</c> = 표 <c>+0x08</c> + 지금 해 - 1480).</summary>
        public int AgeIn(int year) => (Age == NoAge ? WorkFrom - (Year - FirstYear) : Age) + year - FirstYear;

        /// <summary>그해에 술집에 서는 나이인지(<c>0x004797B0</c> — 15~40살).</summary>
        public bool Works(int year) => AgeIn(year) is >= WorkFrom and <= WorkTo;

        /// <summary>마지막으로 술집에 서는 해 — 마흔 살이 되는 해다.</summary>
        [JsonIgnore]
        public int LastYear => Year + (WorkTo - AgeIn(Year));

        /// <summary>성격 이름. 표 밖이면 빈 문자열.</summary>
        [JsonIgnore]
        public string PersonalityName =>
            Personality >= 0 && Personality < Personalities.Length ? Personalities[Personality] : "";

        /// <summary>혈액형 이름. 표 밖이면 빈 문자열.</summary>
        [JsonIgnore]
        public string BloodName => Blood >= 0 && Blood < Bloods.Length ? Bloods[Blood] : "";
    }

    /// <summary>JSON 으로 적어 두는 알맹이.</summary>
    internal sealed record Snapshot(List<Barmaid> Barmaids);

    private readonly List<Barmaid> _rows;

    /// <summary>
    /// 원본 127명 뒤에 <b>더해 넣은 여급</b>(<c>exe-tables/barmaids-added.json</c>, 표 이름 「여급-더한것」) — 원본에 없는
    /// 한양 술집의 윤아 같은 사람이다(요청). 번호는 원본 뒤로 차례대로 매긴다(<see cref="Find"/> 가 차례로 찾는다).
    /// </summary>
    private const string AddedName = "여급-더한것";

    private BarmaidTable(Snapshot snapshot)
    {
        _rows = [.. snapshot.Barmaids];
        foreach (var added in TableCache.Read<Snapshot>(AddedName)?.Data.Barmaids ?? [])
            _rows.Add(added with { Id = _rows.Count });
    }

    /// <summary>
    /// 여급 전부. 운명 코드는 <b>지금 걸음</b>으로 옮겨 낸다. 수첩에서 바꾼 얼굴도 여기서 얹는다.
    /// </summary>
    /// <remarks>
    /// 적어 둔 표에는 EXE 값이 그대로 있고, 사람이 고쳐 둔 코드만
    /// <see cref="BarmaidEdits"/> 가 읽을 때 얹는다 — 표를 다시 굽지 않아도 되고,
    /// 되돌리면 값도 저절로 돌아온다.
    /// </remarks>
    public IReadOnlyList<Barmaid> Barmaids =>
        BarmaidEdits.All.Count == 0
            ? _rows
            : [.. _rows.Select(r => r with { Fortune = CodeOf(r), Face = BarmaidEdits.FaceOf(r.Id) is >= 0 and var face ? face : r.Face })];

    /// <summary>그 여급의 궁합 코드. 사람이 고쳐 둔 것이 있으면 그것이 이긴다.</summary>
    private static int CodeOf(Barmaid her)
    {
        int mine = BarmaidEdits.Of(her.Id);
        return mine >= 0 ? mine : her.Fortune;
    }

    /// <summary>왜 못 읽었는지. 잘 열렸으면 빈 문자열.</summary>
    public static string LastError { get; private set; } = "";

    /// <summary>그 사람. 없으면 null.</summary>
    public Barmaid? Find(int id) =>
        id >= 0 && id < _rows.Count ? Barmaids[id] : null;

    /// <summary>
    /// 그 여급이 술집에 서는 전신 그림(손님 번호) — 개발 창에서 씌운 것이 먼저, 그다음 더한 여급의 제 그림(<see cref="Barmaid.Body"/>,
    /// <c>asset/guest/guest-번호.png</c>). 둘 다 없으면 −1 이고 문화권 그림에서 씨앗으로 고른다.
    /// </summary>
    public static int BodyOf(in Barmaid her) =>
        BarmaidEdits.BodyOf(her.Id) is >= 0 and var edited ? edited : her.Body;

    /// <summary>그 마을 술집에 서는 사람들.</summary>
    public List<Barmaid> InCity(int cityId) => [.. Barmaids.Where(b => b.City == cityId)];

    /// <summary>
    /// 그 마을 술집에 <b>지금</b> 서 있는 여급들(표 차례). 없으면 빈 목록.
    /// </summary>
    /// <remarks>
    /// 원본 술집(<c>0x004A1A90</c> → <c>0x004A1880</c>)은 그 마을 여급 가운데 <b>15~40살인 사람을 모두</b> 자리에 세운다 —
    /// 한 사람만 고르지 않는다. 그래서 제노바는 1495~1500 년에 비안치넷타(1480 년 20살)와 베아트리스(1495 년 15살)가
    /// 함께 서고, 마흔을 넘긴 비안치넷타는 1501 년부터 안 보인다. 예전에는 가장 늦게 나온 한 사람만 세우고 물러나는 일이
    /// 없어, 뒷사람이 나오는 해에 앞사람이 사라졌다(제보).
    /// </remarks>
    /// <param name="away">
    /// 그 자리에 안 서는 여급 — 아내와 마을을 떠난 옛 아내다. 원본 술집은 아내를 건너뛰고(<c>0x004A18CA</c>)
    /// 도시 칸(<c>+0x24</c>)이 맞는 여급만 세운다(<c>0x004A18D4</c>).
    /// </param>
    public List<Barmaid> Working(int cityId, int year, Func<int, bool>? away = null) =>
        [.. Barmaids.Where(b => b.City == cityId && (b.Works(year) || StandsIn(b, year, away)) && away?.Invoke(b.Id) != true)];

    /// <summary>
    /// 앞사람(<see cref="Barmaid.Replaces"/>)이 술집을 비워 대신 서는지 — 앞사람이 나온 해부터 제가 물러나는 해까지,
    /// 앞사람이 아내가 됐거나 마을을 떠났을 때다.
    /// </summary>
    private bool StandsIn(in Barmaid b, int year, Func<int, bool>? away)
    {
        if (b.Replaces < 0 || away == null || Find(b.Replaces) is not { } before) return false;
        return year >= before.Year && year <= b.LastYear && away(before.Id);
    }

    /// <summary>
    /// 그 나이의 주인공이 내는 <b>표시 얼굴 코드</b>. 서른여섯부터 열여섯이 더 붙는다.
    /// </summary>
    /// <param name="fortune">
    /// 주인공의 운명 코드(0~15). <b>초상화 번호가 아니다</b> — 원본은 이것을 주인공 객체의
    /// <c>+0x08</c> 에 따로 들고 있고, 우리도 <c>Player.Fortune</c> 에 따로 적어 둔다.
    /// </param>
    /// <param name="age">지금 나이.</param>
    public static int FortuneOf(int fortune, int age) =>
        FortuneCodes.CodeOf(fortune, age >= AgedFrom);

    /// <summary>
    /// 궁합이 맞는지 — 두 코드가 같거나 하나 차이일 때다(<c>0x00465E90</c>).
    /// </summary>
    /// <remarks>
    /// 여급 도감은 "일치" 만 운명의 반려자로 적어 두었는데, 코드를 보면 <b>±1 도 맞는 것</b>으로
    /// 친다. 그 자리가 <c>je</c> 셋(같음 · -1 · 1)이라 에누리가 없다.
    /// </remarks>
    public static bool Destined(int playerFortune, int barmaidFortune) =>
        Math.Abs(playerFortune - barmaidFortune) <= DestinedGap;

    /// <summary>첫 대화가 올리는 친밀도.</summary>
    public static int LikingGain(bool destined) => destined ? DestinedLike : PlainLike;

    /// <summary>표를 연다. 적어 둔 JSON 이 있으면 그것을 읽는다.</summary>
    public static BarmaidTable? Open(string gameDirectory)
    {
        var snapshot = ExeTable.Open<Snapshot>(CacheName, gameDirectory, ReadFromExe, out string error);
        LastError = error;
        return snapshot == null ? null : new BarmaidTable(snapshot);
    }

    private static Snapshot? ReadFromExe(PeImage exe, out string error)
    {
        error = "";

        var rows = new List<Barmaid>(Count);
        for (int i = 0; i < Count; i++)
        {
            int at = TableVa + i * RowSize;
            string? name = exe.Text(exe.Word(at + 0x00));
            if (name == null) { error = "여급 표에서 이름을 못 읽었습니다"; return null; }

            rows.Add(new Barmaid(i, name,
                                 City: exe.Int(at + 0x24),
                                 Face: exe.Int(at + 0x04),
                                 Zodiac: exe.Int(at + 0x0C),
                                 Blood: exe.Int(at + 0x10),
                                 Fortune: exe.Int(at + 0x14),
                                 Personality: exe.Int(at + 0x18),
                                 Tongues: exe.Int(at + 0x20),
                                 Year: Math.Max(FirstYear, YearBase - exe.Int(at + 0x08)),
                                 Age: exe.Int(at + 0x08)));
        }

        if (rows[0].Name != Probe)
        {
            error = "여급 표가 기대한 모양이 아닙니다(다른 판의 EXE 일 수 있습니다)";
            return null;
        }
        return new Snapshot(rows);
    }
}
