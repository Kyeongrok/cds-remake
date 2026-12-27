using System.Text.Json.Serialization;

namespace CdsHelper.Game.Local.Helpers;

/// <summary>
/// CDS_95.EXE 안의 후원자 표. 이름과 얼굴 번호, 성별, 직업이 들어 있다.
/// </summary>
/// <remarks>
/// <code>
///   표     VA 0x005228B8, 81행 x 60바이트
///   +0x00  이름 ptr("조안 2세", "아르발로·데·브라간사")
///   +0x04  얼굴 번호      +0x08  성별(0 남 · 1 여)
///   +0x10  직업 코드      14 국왕 · 15 교황 · 16 총독 · 17 귀족
///                        18 신부 · 19 상인 · 20 관리 · 21 학자
/// </code>
/// 얼굴 번호는 <see cref="Portraits"/> 의 파트 번호다 — 성별에 따라 MALE.CDS 나 FEMALE.CDS
/// 에서 꺼낸다. 여자 후원자는 둘뿐이다(이자벨 1세, 루크레치아·보르지아).
///
/// 후원자가 81명인 것은 원본 코드와도 맞는다 — 스폰서를 훑는 자리가 <c>cmp ebx, 0x51</c> 이다.
/// 이름에 가운뎃점(·)이 들어가고 차례도 <c>patrons.json</c> 과 달라서, 짝은 이름에서
/// 가운뎃점과 빈칸을 떼고 맞춘다(<see cref="FindByName"/>). 81명 모두 맞는다.
///
/// 안목·재력·명성은 이 표에 없다 — 그쪽은 <c>patrons.json</c> 을 쓴다.
/// </remarks>
public sealed class SponsorTable
{
    /// <summary>알맹이 모양 판. 안목·친밀도·취향 칸을 더하면서 올렸고, 앉는 자리(도시·건물)를 더하며 5, 재력(<c>+0x2C</c>)을 더하며 7 이 됐다.</summary>
    private const int SnapshotVersion = 7;

    private const int TableVa = 0x005228B8;
    private const int RowCount = 81;
    private const int RowSize = 60;

    /// <summary>
    /// 취차(집사)의 얼굴 번호. MALE.CDS 의 것이다.
    /// </summary>
    /// <remarks>
    /// 후원자를 만나러 가면 먼저 이 사람이 나와 안내한다. <b>어느 후원자에게 가든 같은 얼굴이고
    /// 이름이 없다</b> — 후원자 표(81명)에도 없다.
    ///
    /// 원본에서도 후원자와 따로 논다. 시설이 후원자를 물릴 때(<c>0x0044E5D5</c> 의 루프)
    /// 끝에서 <c>this[+0xB8] = this[+0x80]</c> 로 화자를 넣는데, 이 값은 후원자를 못 찾아도
    /// 그대로 들어간다. 그래서 대사 창의 얼굴은 늘 이 사람이고, 후원자 이름만 문구에 끼워진다.
    ///
    /// 번호는 표에 적힌 것이 아니라 얼굴을 눈으로 맞춰 찾은 것이다.
    /// </remarks>
    public const int StewardFace = 229;

    /// <summary>후원자 한 줄.</summary>
    /// <param name="Index">표에서의 차례(0~80). 원본이 쓰는 번호다.</param>
    /// <param name="Name">이름. 가운뎃점이 들어 있다("아르발로·데·브라간사").</param>
    /// <param name="Face">얼굴 번호. <see cref="Portraits"/> 의 파트 번호다.</param>
    /// <param name="IsFemale">여자면 true — 얼굴을 FEMALE.CDS 에서 꺼낸다.</param>
    /// <param name="JobCode">직업 코드 14~21.</param>
    /// <remarks>
    /// 레코드 <b>구조체</b>는 빈 생성자가 늘 있어서, 적어 둔 JSON 을 되읽을 때 어느 것을 쓸지
    /// 일러 주지 않으면 값이 전부 0 으로 들어온다.
    /// </remarks>
    [method: JsonConstructor]
    /// <param name="Eye">안목(<c>+0x20</c>). 이야기를 가늠하는 눈이다.</param>
    /// <param name="Closeness">
    /// 인심(<c>+0x30</c>) — 원본 화면에는 안 나오는 값이라 우리가 붙인 이름이다. 낼 자금(<see cref="Engine.Town.Persuasion.Funds"/>),
    /// 보고 평가(<see cref="Engine.Town.Palace.GradeOf"/>), 모조품 들통(<see cref="Engine.Town.Palace.CounterfeitCaught"/>)이 여기서 갈린다.
    /// 게임 내내 안 바뀐다. 플레이어와의 친밀도(Player.Closeness, 0 에서 시작)와는 딴 값이다 — 칸 이름은 JSON 때문에 그대로 둔다.
    /// </param>
    /// <param name="Tastes">
    /// 좋아하는 갈래(<c>+0x38</c> 의 낮은 여덟 비트). 맞으면 두말없이 원조한다
    /// (<see cref="Engine.Town.Persuasion.Likes"/>).
    /// </param>
    /// <param name="Nation">나라(<c>+0x0C</c>). 추격이 이 나라 도시에서 벌어진다(<c>0x00450140</c>).</param>
    /// <param name="Blood">혈액형(<c>+0x1C</c>, 0~3). 후원자 vtbl+0x1C(<c>0x004AD7A0</c>)가 이 칸을 주고, 성미 셈
    /// <c>0x00477FE0</c> 이 혈액형 표 <c>0x005686F8</c> 의 줄로 쓴다.</param>
    /// <param name="Languages">
    /// 하는 말(<c>+0x3A</c> 워드의 비트, 언어 열넷 차례). 비트가 선 말은 <b>수준 3</b>으로 친다
    /// (vtbl+0x20 = <c>0x004AD7B0</c>) — 설득 들머리의 말 관문이 이것을 본다(<c>0x004AE0B0</c>).
    /// </param>
    /// <param name="City">앉는 도시(<c>+0x24</c>, 게임 도시 번호).</param>
    /// <param name="Building">앉는 건물 코드(<c>+0x28</c>) — 도시 안 건물 번호다. 리스본의 조안·에스토레이트는 14(리스본 상회),
    /// 바르톨로메우·말키오니는 13(말키오니 상회)이다. 시설이 후원자를 물리는 루프(<c>0x0044E5C0</c>)가
    /// 이 둘을 시설의 도시(<c>+0x90</c>)·건물 코드(<c>vtbl[0x48]</c>)와 견준다.</param>
    /// <param name="Appear">나오는 해 − 1480(<c>+0x14</c>). <c>patrons.json</c> 의 등장 해와 81명 모두 같다.</param>
    /// <param name="Zodiac">
    /// 별자리(<c>+0x18</c>, 0~11). 후원자 vtbl+0x28(<c>0x004AD790</c>)이 이 칸을 그대로 주어, 성미 셈 <c>0x00477FE0</c> 이
    /// 별자리 표 <c>0x00568578</c> 의 줄로 쓴다 — 인물처럼 (얼굴 + 혈액형 + 나라) % 12(<c>0x004780B0</c>)로 짓지 않는다.
    /// 판 5 로 적어 둔 옛 JSON 이면 −1 이다.
    /// </param>
    /// <param name="MeetFame">만나는 데 드는 명성(원본에 없는 칸). 0 이면 원본 식대로 안목에서 셈한다(<see cref="HasMeetFame"/>).</param>
    /// <param name="Wealth">
    /// 재력(닢) — 표 <c>+0x2C</c> 의 <b>10000배</b>다(<c>0x004AF11E</c> 가 <c>[후원자+0x2C]</c> 를 읽어 x10000 한다).
    /// 설득의 재력 판정(<c>0x004AF113</c>)과 후원자 지갑이 이 값이다.
    /// </param>
    public readonly record struct Sponsor(int Index, string Name, int Face, bool IsFemale,
                                          int JobCode, int Eye = 0, int Closeness = 0,
                                          int Tastes = 0, int Nation = -1, int Blood = 0,
                                          int Languages = 0, int City = -1, int Building = -1,
                                          int Appear = 0, int Zodiac = -1, int Wealth = 0, int Retire = 0,
                                          int MeetFame = 0)
    {
        /// <summary>
        /// 만나는 데 드는 명성을 따로 정했는지 — <see cref="MeetFame"/> 가 0 보다 크면 문간(안목 x 70 · 왕궁 x 100)과
        /// 설득 관문(안목 x 100 ≤ 명성 + 1500)을 둘 다 이 값 하나로 갈음한다. 원본에 없는 칸이라 표에 적은 사람만 쓴다
        /// (제노바의 카를로·첸토리오네 500 — 개인 이야기 없는 제노바 주인공이 처음부터 만나게, 요청).
        /// </summary>
        public bool HasMeetFame => MeetFame > 0;

        /// <summary>
        /// 그 해에 자리를 지키는지 — 나와 있고, 물러나는 해(<see cref="Retire"/>)가 아직 안 왔다. 원본 81명은 물러나는 해가
        /// 없고(0) 같은 자리에 다음 사람이 나와야 비킨다. 더해 넣은 후원자만 해를 적는다(메흐메트 2세 1510, 건의) —
        /// <c>patrons.json</c> 의 <c>retireYear</c> 와 같이 그 해부터 안 나온다.
        /// </summary>
        public bool Serves(int year) => YearsIn(year) >= 0 && (Retire <= 0 || year < Retire);

        /// <summary>
        /// 그 해에 이 사람이 나와 있은 햇수(<c>vtbl[0x0C]</c> = <c>0x004ADA80</c>: 해 − 1480 − <c>+0x14</c>). 음수면 아직 안 나왔다.
        /// </summary>
        public int YearsIn(int year) => year - FirstYear - Appear;
        /// <summary>직업 이름. 모르는 코드면 빈 문자열.</summary>
        public string Job => JobCode switch
        {
            14 => "국왕", 15 => "교황", 16 => "총독", 17 => "귀족",
            18 => "신부", 19 => "상인", 20 => "관리", 21 => "학자",
            _ => "",
        };

        /// <summary>
        /// 부르는 말. 집사도 후원자도 이 말로 부른다("자노·프레고소 <b>각하</b>의 집사입니다").
        /// </summary>
        /// <remarks>
        /// 원본의 <c>0x004A2EA0</c> 그대로다 — 직업 코드에서 14 를 빼 점프표(<c>0x004A2EE4</c>)를
        /// 타고, 표 밖이면 "변호사" 로 물러선다. 총독·귀족·관리가 다 "각하" 를 쓴다.
        /// </remarks>
        public string Honorific => JobCode switch
        {
            14 => "폐하",
            15 => "예하",
            16 or 17 or 20 => "각하",
            18 => "신부님",
            19 => "회장님",
            21 => "박사님",
            _ => "변호사",
        };
    }

    /// <summary>적어 둔 표 이름(표 자리 <c>exe-tables\sponsors.json</c> — 앱과 함께 깔린다). 손으로 고친 수치는 <see cref="SponsorEdits"/> 가 얹는다.</summary>
    private const string CacheName = "후원자표";

    /// <summary>JSON 으로 적어 두는 알맹이.</summary>
    internal sealed record Snapshot(List<Sponsor> Sponsors);

    private readonly List<Sponsor> _sponsors;
    private readonly Dictionary<string, Sponsor> _byName;

    /// <summary>
    /// 원본 81명 뒤에 <b>더해 넣은 후원자</b>(<c>exe-tables/sponsors-added.json</c>, 표 이름 「후원자-더한것」) — 원본에 없는
    /// 오스만 쪽 같은 사람이다(메흐메트 2세 · 이스탄불 세라그리오 궁전, 건의). 번호(<see cref="Sponsor.Index"/>)는 81 부터다.
    /// 짝이 되는 <c>patrons.json</c> 줄(취향 · 명성 · 등장 해)도 함께 더해 둔다.
    /// </summary>
    private const string AddedName = "후원자-더한것";

    private SponsorTable(Snapshot snapshot)
    {
        var sponsors = new List<Sponsor>(snapshot.Sponsors);
        int next = sponsors.Count == 0 ? 0 : sponsors.Max(s => s.Index) + 1;
        foreach (var added in TableCache.Read<Snapshot>(AddedName)?.Data.Sponsors ?? [])
            if (!sponsors.Any(s => Key(s.Name) == Key(added.Name)))
                sponsors.Add(added with { Index = Math.Max(added.Index, next++) });
        // 도구 앱 · 커스텀 팩이 고친 수치(안목 · 인심 · 자리 …)를 번호로 얹는다 — 이름은 안 바뀐다.
        _original = new List<Sponsor>(sponsors);
        for (int i = 0; i < sponsors.Count; i++) sponsors[i] = SponsorEdits.Apply(sponsors[i]);
        _sponsors = sponsors;
        _byName = [];
        foreach (var s in sponsors) _byName[Key(s.Name)] = s;
    }

    /// <summary>왜 못 읽었는지. 잘 열렸으면 빈 문자열.</summary>
    public static string LastError { get; private set; } = "";

    /// <summary>표에 있는 후원자 전부.</summary>
    public IReadOnlyList<Sponsor> Sponsors => _sponsors;

    private readonly List<Sponsor> _original;

    /// <summary>손으로 고친 것(<see cref="SponsorEdits"/>)을 얹기 전의 그 후원자 — 고치는 창이 고친 칸만 가리려고 쓴다.</summary>
    public Sponsor? OriginalOf(int index) => _original.FirstOrDefault(s => s.Index == index) is { Name: not null } s ? s : null;

    /// <summary>이름으로 찾는다. 가운뎃점과 빈칸은 무시한다. 없으면 null.</summary>
    public Sponsor? FindByName(string name) =>
        _byName.TryGetValue(Key(name), out var s) ? s : null;

    /// <summary>
    /// 이름으로만 적던 옛 세이브의 만난 사람에서 후원자 번호를 골라낸다.
    /// </summary>
    /// <remarks>
    /// 옛 세이브는 알현을 <c>patrons.json</c> 이름("페르난 마르틴스")으로, 이야기 대본(<c>38 12</c>)을 표 이름("페르난·마르틴스")으로
    /// 적었다. 인물은 늘 표 이름이라, <b>같은 이름의 인물이 있는 표 이름</b>(알브켈케)은 인물을 만난 것으로 보고 뺀다(버그 리포트 #133).
    /// </remarks>
    public List<int> MetFromNames(IEnumerable<string> names)
    {
        var people = PersonTable.Open();
        return [.. names.Where(n => people.FindByName(n) is null)
                        .Select(FindByName).OfType<Sponsor>().Select(s => s.Index).Distinct()];
    }

    /// <summary>앉는 자리(도시·건물)를 아는 표인지 — 판 4 로 적어 둔 옛 JSON 이면 다 -1 이다.</summary>
    public bool KnowsSeats => _sponsors.Any(s => s.City >= 0 && s.Building >= 0);

    /// <summary>판이 열리는 해 — <c>0x004ADA80</c> 의 <c>0x5C8</c>.</summary>
    public const int FirstYear = 1480;

    /// <summary>
    /// 그 해에 그 도시 그 건물에 앉는 후원자. 없으면 null.
    /// </summary>
    /// <remarks>
    /// 원본이 시설마다 후원자를 물리는 루프(<c>0x0044E5C0</c>) 그대로다.
    /// <code>
    ///   44e5d5  i = 0..80  후원자 i 의 도시(+0x24) == 시설 도시(+0x90)
    ///   44e5f7             · 건물(+0x28) == 시설 건물 코드(vtbl[0x48])
    ///   44e60b             · 자리 임자인가(vtbl[0x38] = 0x004ADD70) 면 그 사람을 +0xB4 에 물린다
    ///   4add70  자리 임자 = 나와 있고(햇수 ≥ 0), 같은 자리의 나와 있는 누구보다 햇수가 크지 않다
    /// </code>
    /// 곧 <b>같은 자리에서는 가장 늦게 나온 사람</b>이 앉는다 — 국왕이 바뀌면 새 국왕이 잇는다. 은퇴 해는 따로 없다.
    /// 예전에는 직업으로 건물 <b>종류</b>만 맞춰 앉혀서, 상관이 둘인 리스본에서 조안·에스토레이트가
    /// 리스본 상회와 말키오니 상회 두 곳에 다 앉았다.
    /// </remarks>
    public Sponsor? SeatedAt(int city, int building, int year)
    {
        Sponsor? holder = null;
        foreach (var s in _sponsors)
        {
            if (s.City != city || SeatOf(s) != building || !s.Serves(year)) continue;
            if (holder is not { } best || s.YearsIn(year) < best.YearsIn(year)) holder = s;
        }
        return holder;
    }

    /// <summary>
    /// 그 해에 그 사람이 제 자리의 <b>현역</b>인지(<c>vtbl[0x38]</c> = <c>0x004ADD70</c>) — 나와 있고, 같은 자리에
    /// 더 늦게 나온 사람이 없다. 물러났거나 아직 안 나왔으면 거짓이다.
    /// </summary>
    public bool IsSeated(Sponsor sponsor, int year) =>
        SeatedAt(sponsor.City, SeatOf(sponsor), year)?.Name == sponsor.Name;

    /// <summary>그 사람의 재임 — 자리에 앉는 해와 비키는 해(안 정해졌으면 0), 앞사람과 뒷사람.</summary>
    public readonly record struct Reign(int From, int Until, Sponsor? Before, Sponsor? After)
    {
        /// <summary>「1495 ~ 1506」. 비키는 해가 없으면 「1506 ~」.</summary>
        public string Years => Until > 0 ? $"{From} ~ {Until}" : $"{From} ~";
    }

    /// <summary>
    /// 그 사람의 재임을 셈한다. 원본 81명은 물러나는 해가 없으므로, 같은 자리에 더 늦게 나오는 첫 사람의 해가 비키는 해다
    /// (<see cref="SeatedAt"/>). 더한 사람은 적어 둔 해(<see cref="Sponsor.Retire"/>)가 먼저 오면 그 해다.
    /// </summary>
    public Reign ReignOf(Sponsor s)
    {
        int seat = SeatOf(s), from = FirstYear + s.Appear, until = s.Retire;
        foreach (var other in _sponsors)
        {
            int year = FirstYear + other.Appear;
            if (other.City == s.City && SeatOf(other) == seat && year > from && other.Serves(year)
                && (until <= 0 || year < until)) until = year;
        }
        return new Reign(from, until, from > FirstYear ? SeatedAt(s.City, seat, from - 1) : null,
                         until > 0 ? SeatedAt(s.City, seat, until) : null);
    }

    /// <summary>
    /// 앉는 건물 — 표 값(<c>+0x28</c>)에 우리가 고친 자리를 덮는다.
    /// </summary>
    /// <remarks>
    /// <b>에라스무스</b>(런던 · 표에는 건물 0)는 <b>원본에서 아무 데서도 못 만난다</b>. 후원자를 물리는 루프
    /// <c>0x0044E5C0</c> 을 가진 시설은 여섯 갈래뿐이고, 그 건물 코드(<c>vtbl[0x48]</c>)가 2(<c>0x0048F5C0</c>) ·
    /// 3(<c>0x0048F7F0</c>) · 12(<c>0x00490430</c>) · 13(<c>0x00490680</c>) · 14(<c>0x00490810</c>) · 15(<c>0x004909A0</c>)다.
    /// 코드 0(항구)은 없고, 81명 가운데 이 여섯 밖의 값을 가진 사람은 에라스무스 하나다.
    /// 그래도 한 사람을 통째로 잃지 않도록 <b>우리가 고쳐</b> 신부 자리인 <b>런던 교회(건물 3, 캔터베리 대성당)</b>에 앉힌다.
    /// </remarks>
    public static int SeatOf(Sponsor s) =>
        s.City == LondonCity && s.Building == HarborCode && Key(s.Name).Contains("에라스무스") ? LondonChurch : s.Building;

    /// <summary>런던 · 항구 건물 코드 · 런던 교회(캔터베리 대성당) 건물 번호.</summary>
    private const int LondonCity = 38, HarborCode = 0, LondonChurch = 3;

    /// <summary>이름 맞추기용 열쇠 — 가운뎃점과 빈칸을 뗀다.</summary>
    private static string Key(string name) =>
        name.Replace("·", "").Replace(" ", "");

    /// <summary>
    /// 표를 연다. 적어 둔 JSON 이 있으면 그것을 읽고, 없거나 판이 갈렸으면 EXE 에서 읽어
    /// 적어 둔다. 둘 다 없을 때만 null 이다.
    /// </summary>
    public static SponsorTable? Open(string gameDirectory)
    {
        var snapshot = ExeTable.Open<Snapshot>(CacheName, gameDirectory, ReadFromExe,
                                              out string error, SnapshotVersion);
        LastError = error;
        return snapshot == null ? null : new SponsorTable(snapshot);
    }

    /// <summary>EXE 에서 후원자 줄을 읽어 낸다.</summary>
    private static Snapshot? ReadFromExe(PeImage exe, out string error)
    {
        error = "";

        var sponsors = new List<Sponsor>(RowCount);
        for (int k = 0; k < RowCount; k++)
        {
            int row = TableVa + k * RowSize;
            var name = exe.Text(exe.Word(row + 0x00));
            if (string.IsNullOrEmpty(name)) continue;

            sponsors.Add(new Sponsor(
                Index: k,
                Name: name,
                Face: exe.Int(row + 0x04),
                IsFemale: exe.Int(row + 0x08) == 1,
                JobCode: exe.Int(row + 0x10),
                Eye: exe.Int(row + 0x20),
                Closeness: exe.Int(row + 0x30),
                Tastes: exe.Int(row + 0x38) & 0xFF,
                Nation: exe.Int(row + 0x0C),
                Blood: exe.Int(row + 0x1C),
                Languages: (exe.Int(row + 0x38) >> 16) & 0xFFFF,
                City: exe.Int(row + 0x24),
                Building: exe.Int(row + 0x28),
                Appear: exe.Int(row + 0x14),
                Zodiac: exe.Int(row + 0x18),
                Wealth: exe.Int(row + 0x2C) * 10000));
        }

        // 판이 다른 EXE 를 잘못 읽지 않도록 첫 줄을 확인한다.
        if (sponsors.Count == 0 || sponsors[0].Name != "조안 2세")
        {
            error = "후원자 표가 기대한 모양이 아닙니다(다른 판의 EXE 일 수 있습니다)";
            return null;
        }
        return new Snapshot(sponsors);
    }
}
