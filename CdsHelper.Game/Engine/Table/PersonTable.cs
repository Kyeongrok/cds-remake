namespace CdsHelper.Game.Local.Helpers;

/// <summary>
/// 인물 표 — 281명. 술집·여관에 앉는 사람과 부하 후보가 여기서 온다.
/// </summary>
/// <remarks>
/// <b>적어 둔 <c>인물표.json</c> 이 원본이다.</b> 인물은 EXE 의 정적 표가 아니라 세이브에만
/// 있어서 예전에는 <c>SAVEDATA.CDS</c> 를 그때그때 뜯어 읽었는데, 그러면 게임이 남의
/// 세이브에 매인다 — 세이브가 없으면 술집이 텅 비고, 고치려면 남의 세이브를 건드려야 했다.
/// 그래서 한 번만 구워 두고 그 뒤로는 <b>세이브를 보지 않는다</b>.
///
/// <code>
///   켠 커스텀 팩의 persons-edits.json            팩이 고친 줄  ← 아래 표 위에 번호로 얹는다(고친 줄만 든다)
///   표 자리(exe-tables)의 persons-edits.json     사람이 고친 것 ← 있으면 이것(개발 · 팩 없음일 때 개발도구가 적는다)
///   실행 파일 옆 persons.json                    같이 깔린 본   ← 이것이 유일한 기본 표
///   세이브(SAVEDATA.CDS)                          씨앗          ← 기본 표가 없을 때만
///   아무것도 없다                                 빈 표 — 술집에는 지나가는 사람만 선다
/// </code>
/// 표 자리는 설치판에서 <c>%LOCALAPPDATA%\CdsHelper\current\exe-tables</c> 라 업데이트가 통째로 갈아 끼운다 — 업데이트 뒤에도
/// 남길 값은 커스텀 팩(<see cref="CustomPacks"/>, <c>%APPDATA%\CdsHelper\packs</c>)에 고친다. 팩은 이름을 못 바꾼다 —
/// 고용한 부하 · 술집 손님은 세이브가 이름으로 찾는다.
///
/// <b>본이 같이 깔리므로 세이브가 아예 없어도 게임이 돈다.</b> 본은 이 프로젝트의
/// <c>CdsHelper\인물표.json</c> 하나이며 게임 exe 옆으로 복사된다.
///
/// 도시 표(<see cref="CityTable"/>)와 규칙이 반대다. 그쪽은 원본(앱 DB)이 늘 살아 있어
/// 원본을 먼저 보지만, 여기서는 <b>적어 둔 것이 곧 원본</b>이라 다시 굽는 것은 사람이
/// 시킬 때뿐이다(<see cref="Bake"/>).
///
/// 칸의 뜻은 볼트 <c>72.분석-인물 이동(역사 항해사와 매달 굴림)</c> 에 있다.
/// </remarks>
public sealed class PersonTable
{
    /// <summary>사람이 고친 표의 파일 이름.</summary>
    private const string CacheName = "인물표-고친것";

    /// <summary>파일 이름을 바꾸기 전 버전의 편집 캐시 이름.</summary>
    private const string LegacyCacheName = "인물표";

    /// <summary>
    /// 실행 파일 옆에 같이 깔리는 본의 파일 이름. 고친 표(<see cref="CacheName"/>)와 이름이 다르다 —
    /// 둘을 한 이름으로 읽으면 본을 못 찾아 새로 받은 사람의 술집이 빈다.
    /// </summary>
    private const string ShippedName = "persons";   // 실행 파일 옆 persons.json — 파일 이름은 ASCII 로 둔다(TableCache 이름 표)

    /// <summary>알맹이 모양 판. 칸을 더하면 올린다 — 옛 파일은 버리고 다시 굽는다.</summary>
    private const int Shape = 2;

    /// <summary>인물 칸 수. EXE 가 못박은 값이다(<c>0x004319D0</c> 의 <c>cmp eax, 0x119</c>).</summary>
    public const int Count = 281;

    /// <summary>기술 열셋 · 언어 열넷 · 능력 여섯.</summary>
    public const int SkillCount = 13, LangCount = 14, StatCount = 6;

    /// <summary>번호 이 앞은 역사 항해사다 — <c>HISTCHR.CDS</c> 각본이 옮긴다.</summary>
    public const int VoyagerCount = 14;

    /// <summary>번호 이 뒤는 이벤트 인물·괴물·누적 캐릭터라 달마다 굴리지 않는다.</summary>
    public const int MovingEnd = 201;

    /// <summary>도시 칸 수. 이 밖의 번호는 "없음" 이다(<c>0x00429950</c> 의 <c>cmp eax, 0xE2</c>).</summary>
    public const int CityCount = 226;

    /// <summary>건물 번호.</summary>
    public const int Tavern = 4, Inn = 5;

    /// <summary>고용 상태. 2 라야 부하로 삼을 수 있다.</summary>
    /// <remarks>
    /// 원본의 인물 갈래 <c>+0xE8</c>(세이브 <c>+0x62</c>)다. 말을 걸면 <c>0x004A4DE0</c> 이 뜀표 <c>0x004A4E40</c> 으로
    /// 가른다 — <b>0 역사 항해자 · 4 누적 캐릭터</b>는 일기토 차림표(<c>0x004A4AA0</c>), 1·2 는 고용 쪽(<c>0x004A4BB0</c>),
    /// 3 은 <c>0x004A45E0</c> 이다.
    /// </remarks>
    public const int Voyager = 0, TalkOnly = 1, Hireable = 2, Hired = 3, Retired = 4;

    /// <summary>
    /// 그 고용 상태면 술집에서 부하로 삼을 수 있는지 — 2 라야 한다. 모드 「대화만 되던 인물 고용」을 켜면 1(대화만)도 된다.
    /// </summary>
    public static bool CanHire(int hire) =>
        hire == Hireable || (hire == TalkOnly && Settings.GameSettings.HireTalkOnly);

    /// <summary>
    /// 인물 한 명. 고치는 창이 이것을 그대로 묶으므로 <b>갈아 끼울 수 있는 칸</b>이다.
    /// </summary>
    public sealed class Row
    {
        /// <summary>인물 번호. 그림을 고르는 씨앗으로도 쓴다.</summary>
        public int Id { get; set; }

        public string First { get; set; } = "";
        public string Last { get; set; } = "";

        /// <summary>등급 0~3. 2 이상이면 술집, 아니면 여관에 앉는다.</summary>
        public int Grade { get; set; }

        public int Fame { get; set; }

        /// <summary>소재 도시. <b>-1 이면 어느 도시에도 없다</b>(이동 중이거나 미배치).</summary>
        public int City { get; set; } = -1;

        /// <summary>건물. 4 주점 · 5 여관 · -1 없음.</summary>
        public int Building { get; set; } = -1;

        public int Age { get; set; }

        /// <summary>고용 상태. 1 대화만 · 2 고용가능 · 3 고용중.</summary>
        public int Hire { get; set; }

        /// <summary>이동 갈래. 0 해역 · 1 문화권 · 2 안 움직임 · 3 나라.</summary>
        public int Kind { get; set; }

        /// <summary>등장 여부. 0 이면 나오지 않는다.</summary>
        public int Appear { get; set; }

        /// <summary>목적지 도시. -1 이면 가는 데가 없다.</summary>
        public int Dest { get; set; } = -1;

        /// <summary>
        /// 떠나 온 도시. 길 위에 있는 동안만 선다(원본의 <c>[인물+0x100]</c> 출발 좌표 몫이다).
        /// </summary>
        public int From { get; set; } = -1;

        /// <summary>날 셈. 음수면 그만큼 더 쉰다(도착하면 -60 이 박힌다).</summary>
        public int Wait { get; set; }

        /// <summary>
        /// 계약금 밑값(세이브 <c>+0x66</c>). 부하로 들일 때 <c>밑값 x (10 - 웅변) / 3</c> 닢을 부른다
        /// (<c>0x00453940</c>).
        /// </summary>
        public int Fee { get; set; }

        /// <summary>얼굴 코드.</summary>
        public int Face { get; set; }

        /// <summary>여자 얼굴이면 참이다. 옛 인물표에는 없으므로 기본값은 거짓이다.</summary>
        public bool Female { get; set; }

        /// <summary>능력 여섯. <b>세이브에 적힌 날값</b>이라 원본이 쓰는 값보다 하나 크다.</summary>
        public int[] Stats { get; set; } = new int[StatCount];

        /// <summary>기술 열셋(0~3). 차례는 <see cref="Support.Local.Models.Skill.Names"/> 와 같다.</summary>
        public int[] Skills { get; set; } = new int[SkillCount];

        /// <summary>언어 열넷(0~3).</summary>
        public int[] Languages { get; set; } = new int[LangCount];

        /// <summary>이름·성을 이어 놓은 것. 셈해 내는 것이라 적어 두지 않는다.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public string Name => (First, Last) switch
        {
            ("", "") => "???",
            (var f, "") => f,
            ("", var l) => l,
            var (f, l) => $"{f}·{l}",
        };

        /// <summary>칸이 모자란 옛 파일을 읽었을 때를 메운다.</summary>
        internal Row Fixed()
        {
            // 이름은 표준 표기(StandardText)를 거친다 — 발견물 「인디언」 · 「호텐토트족」 · 「만타」와 그 족장·괴물의 이름이
            // 어긋나지 않게. 바뀌는 것은 홋텐토트의 족장 · 인디안의 추장 · 맨터 셋뿐이다.
            First = StandardText.Apply(First);
            Last = StandardText.Apply(Last);
            Stats = Sized(Stats, StatCount);
            Skills = Sized(Skills, SkillCount);
            Languages = Sized(Languages, LangCount);
            return this;
        }

        private static int[] Sized(int[]? source, int want)
        {
            var made = new int[want];
            for (int i = 0; source != null && i < Math.Min(source.Length, want); i++)
                made[i] = source[i];
            return made;
        }
    }

    /// <summary>JSON 으로 적어 두는 알맹이.</summary>
    /// <param name="Year">
    /// 이 표를 구운 해. 적힌 나이가 <b>그 해</b>의 나이다 — 0 이면 모르는 것이라
    /// 나이를 그대로 쓴다.
    /// </param>
    internal sealed record Snapshot(List<Row> People, int Year = 0);

    private readonly List<Row> _rows;

    private PersonTable(List<Row> rows, int year = 0)
    {
        _rows = rows;
        Year = year;
    }

    /// <summary>
    /// 이 표를 구운 해. 적힌 나이가 그 해의 나이다. 모르면 0.
    /// </summary>
    /// <remarks>
    /// <b>원본은 사람에게 해마다 한 살을 먹인다.</b> 1480년 세이브와 1517년 세이브를
    /// 맞대 보면 나이 차가 사람마다 <b>꼭 37</b>이다(코론 29↔66 · 페르난 46↔83 ·
    /// 에스칸데 7↔44). 그러니 표에 적힌 나이는 「그 해의 나이」일 뿐이고, 다른 해를
    /// 셈하려면 해를 알아야 한다.
    /// </remarks>
    public int Year { get; }

    /// <summary>그 사람이 <paramref name="on"/> 해에 몇 살인가.</summary>
    public int AgeOn(Row row, int on) => Year <= 0 ? row.Age : row.Age + (on - Year);

    /// <summary>
    /// 그 사람이 그 해에 <b>돌아다니는가</b> — 등장했고 열여덟에서 예순 사이다.
    /// </summary>
    /// <remarks>원본의 <c>0x004322B0</c> 이다. 이 문턱이 곧 사람이 나타나고 스러지는 때다.</remarks>
    public bool ActiveOn(Row row, int on)
    {
        if (row.Appear == 0) return false;
        int age = AgeOn(row, on);
        return age is >= Youngest and <= Oldest;
    }

    /// <summary>움직일 수 있는 나이. <c>0x004322B0</c> 의 <c>0x12</c> ~ <c>0x3C</c> 다.</summary>
    public const int Youngest = 18, Oldest = 60;

    /// <summary>인물 전부. 차례는 번호 차례다.</summary>
    public IReadOnlyList<Row> People => _rows;

    /// <summary>표가 비었는지. 세이브도 없고 적어 둔 것도 없을 때 그렇다.</summary>
    public bool IsEmpty => _rows.Count == 0;

    /// <summary>어디서 왔는지 — 게임데이터 창과 고치는 창의 상태줄이 보여 준다.</summary>
    public static string Source { get; private set; } = "";

    /// <summary>왜 못 읽었는지. 잘 됐으면 빈 문자열.</summary>
    public static string LastError { get; private set; } = "";

    /// <summary>표가 고쳐졌을 때 알린다 — 들고 있던 쪽이 다시 읽는다.</summary>
    public static event Action? Changed;

    /// <summary>
    /// 표를 고칠 때마다 하나씩 오른다. 표를 들고 있는 쪽이 이 값만 견주면 되므로
    /// <see cref="Changed"/> 를 물지 않아도 된다(게임의 <c>Game.Roster</c> 가 그렇게 한다).
    /// </summary>
    public static int Revision { get; private set; }

    /// <summary>그 인물. 없으면 null.</summary>
    /// <remarks>더한 인물(286~, <see cref="AddedPersons"/>)은 표에 없어 그 줄을 지어 낸다 — 대본 화자 이름 · 만남 · 일기토가 쓴다.</remarks>
    public Row? Find(int id) => _rows.FirstOrDefault(r => r.Id == id)
        ?? (AddedPersons.Find(id) is { } added ? AddedPersons.RowOf(added, id) : null);

    /// <summary>
    /// 그 자리 부하의 줄 — <b>인물 번호로</b> 찾는다(<see cref="Support.Local.Models.Player.MateIdAt"/>). 번호를 모르는 자리(옛 세이브)만
    /// 이름으로 물러선다. 언어 · 기능은 표 값 그대로라 세상(<see cref="PersonWorld"/>)이 아니라 이 표에서 읽어도 같다.
    /// </summary>
    public Row? MateRow(Support.Local.Models.Player player, int slot)
    {
        string name = player.MateAt(slot);
        if (name.Length == 0) return null;
        int id = player.MateIdAt(slot);
        return id >= 0 ? Find(id) : FindByName(name);
    }

    /// <summary>함대에 탄 부하들의 줄(빈 자리는 빼고).</summary>
    public List<Row> MateRows(Support.Local.Models.Player player) =>
        [.. Enumerable.Range(0, Support.Local.Models.Player.MaxMates).Select(slot => MateRow(player, slot)).OfType<Row>()];

    /// <summary>이름으로 한 줄 — 원본 표에 없으면 더한 인물(<see cref="AddedPersons"/>)에서 찾는다. 부하 특기 · 성별을 볼 때 쓴다.</summary>
    public Row? FindByName(string name)
    {
        if (_rows.FirstOrDefault(r => r.Name == name) is { } row) return row;
        for (int i = 0; i < AddedPersons.All.Count; i++)
        {
            var added = AddedPersons.RowOf(AddedPersons.All[i], AddedPersons.FirstId + i);
            if (added.Name == name) return added;
        }
        return null;
    }

    private static PersonTable? _shared;
    private static int _sharedRevision;

    /// <summary>
    /// <b>읽기만</b> 할 때 쓰는 한 벌 — 표가 고쳐질 때(<see cref="Revision"/>)만 다시 읽는다. 도시 창처럼 창이 앞에 올 때마다
    /// 부하 줄을 보는 자리에서 <see cref="Open"/> 을 부르면 그때마다 파일을 통째로 풀어 버벅거렸다(제보). 고칠 표는 <see cref="Open"/> 으로 연다.
    /// </summary>
    public static PersonTable Shared
    {
        get
        {
            if (_shared != null && _sharedRevision == Revision) return _shared;
            int revision = Revision;
            var table = Open();
            if (table.IsEmpty) return table;   // 못 읽은 것은 담아 두지 않는다
            _sharedRevision = revision;
            return _shared = table;
        }
    }

    /// <summary>
    /// 표를 연다. 적어 둔 <c>인물표.json</c> 을 먼저 보고, 없으면 세이브에서 한 번 굽는다.
    /// </summary>
    /// <param name="seedSavePath">
    /// 적어 둔 것이 없을 때 구울 씨앗 세이브. null 이면 <see cref="Settings.AppSettings"/> 가
    /// 기억하는 마지막 세이브를 쓴다.
    /// </param>
    public static PersonTable Open(string? seedSavePath = null)
    {
        var table = OpenBase(seedSavePath);
        InPack = false;
        if (table.IsEmpty || TableCache.ReadPack<Snapshot>(CacheName) is not { } pack) return table;

        // 켠 커스텀 팩 — 고친 줄만 들어 있다. 번호로 짝지어 갈아 끼우되 이름은 본 것을 둔다(팩은 이름을 못 바꾼다).
        if (pack.Version != Shape)
        {
            TableCache.NoteSkipped(CacheName, $"표 형식이 다릅니다(팩 {pack.Version} · 게임 {Shape})");
            return table;
        }
        foreach (var row in pack.Data.People)
        {
            int at = table._rows.FindIndex(r => r.Id == row.Id);
            if (at < 0) continue;
            var fixedRow = row.Fixed();
            fixedRow.First = table._rows[at].First;
            fixedRow.Last = table._rows[at].Last;
            table._rows[at] = fixedRow;
        }
        InPack = true;
        Source = $"커스텀 팩 · {Source}";
        return table;
    }

    /// <summary>지금 쓰는 표에 켠 커스텀 팩의 줄이 얹혀 있는지.</summary>
    public static bool InPack { get; private set; }

    /// <summary>팩을 빼고 연 표 — 기본 자리의 고친 것 · 같이 깔린 본 · 씨앗 세이브 차례.</summary>
    private static PersonTable OpenBase(string? seedSavePath)
    {
        LastError = "";

        // ① 사람이 고친 것(기본 자리)
        var saved = TableCache.ReadBase<Snapshot>(CacheName);
        if (saved == null)
        {
            var legacy = TableCache.ReadBase<Snapshot>(LegacyCacheName);
            if (legacy is { Version: Shape } && legacy.Data.People.Count > 0)
            {
                saved = legacy;
                MigrateLegacyCache(legacy);
            }
        }
        if (saved is { Version: Shape } && saved.Data.People.Count > 0)
        {
            Edited = true;
            Source = saved.Source.Length > 0 ? saved.Source : CacheName + ".json";
            return new PersonTable(WithSex(WithFees(Fix(saved.Data.People))), saved.Data.Year);
        }
        Edited = false;

        // ② 같이 깔린 본
        if (Shipped() is { People.Count: > 0 } shipped)
        {
            Source = "인물표.json";
            return new PersonTable(shipped.People, shipped.Year);
        }

        // ③ 씨앗 세이브 — 본까지 없는 자리에서만 온다
        string? seed = seedSavePath ?? Support.Local.Settings.AppSettings.LastSaveFilePath;
        if (PersonFile.ReadAll(seed) is { } baked)
        {
            Source = System.IO.Path.GetFileName(seed) ?? "SAVEDATA.CDS";
            return new PersonTable(baked, PersonFile.LastYear);
        }

        LastError = PersonFile.LastError;
        Source = "";
        return new PersonTable([]);
    }

    /// <summary>지금 쓰는 표가 사람이 고쳐 둔 것인지. 아니면 같이 깔린 본이다.</summary>
    public static bool Edited { get; private set; }

    /// <summary>실행 파일 옆에 같이 깔린 본. 없으면 null.</summary>
    /// <remarks>
    /// 본은 손으로 굽는 것이라 <see cref="TableCache"/> 의 껍데기(<c>Stamp</c>·<c>Data</c>)가
    /// 있을 수도 없을 수도 있다. 둘 다 받아 준다.
    /// </remarks>
    private static Snapshot? Shipped()
    {
        try
        {
            string path = System.IO.Path.Combine(AppContext.BaseDirectory, ShippedName + ".json");
            if (!System.IO.File.Exists(path)) return null;

            string text = System.IO.File.ReadAllText(path);
            var bare = System.Text.Json.JsonSerializer.Deserialize<Snapshot>(text);
            if (bare?.People is { Count: > 0 }) return bare with { People = Fix(bare.People) };

            var wrapped = System.Text.Json.JsonSerializer
                .Deserialize<TableCache.Cached<Snapshot>>(text);
            return wrapped?.Data.People is { Count: > 0 }
                ? wrapped.Data with { People = Fix(wrapped.Data.People) } : null;
        }
        catch (Exception ex)
            when (ex is System.IO.IOException or UnauthorizedAccessException
                     or System.Text.Json.JsonException)
        {
            LastError = ex.Message;
            return null;
        }
    }

    private static List<Row> Fix(List<Row> rows) => rows.Select(r => r.Fixed()).ToList();

    /// <summary>
    /// 고친 표에 <b>여자 얼굴 칸</b>을 본에서 메운다 — 그 칸이 생기기 전에 고쳐 둔 표에는 빠져 있어,
    /// 그대로 두면 여자 인물이 <c>MALE.CDS</c> 의 같은 번호 얼굴로 뜬다.
    /// </summary>
    private static List<Row> WithSex(List<Row> rows)
    {
        if (Shipped() is not { } shipped) return rows;
        var women = shipped.People.Where(r => r.Female).Select(r => r.Id).ToHashSet();
        foreach (var row in rows)
            if (women.Contains(row.Id)) row.Female = true;
        return rows;
    }

    private static void MigrateLegacyCache(TableCache.Cached<Snapshot> saved)
    {
        TableCache.WriteBase(CacheName, saved with { Source = CacheName + ".json" });
        try
        {
            string migrated = TableCache.BasePathFor(CacheName);
            if (System.IO.File.Exists(migrated))
                System.IO.File.Delete(TableCache.BasePathFor(LegacyCacheName));
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine($"[PersonTable] 이전 편집 캐시를 지우지 못했습니다: {ex.Message}");
        }
    }

    /// <summary>세이브가 제독 자리로 쓴 줄에 남는 채움 나이. 그 줄은 나이·등급·명성이 모두 끝값이다.</summary>
    private const int FillerAge = 255;

    /// <summary>
    /// 고쳐 둔 표의 빈 곳을 같이 깔린 본에서 번호대로 채운다.
    /// <list type="bullet">
    ///   <item>계약금 칸이 생기기 전에 고친 표는 밑값이 모두 0 이다.</item>
    ///   <item>씨앗 세이브가 바르톨로메우·디아스(0번)로 논 판이라 그 줄 나이가 채움값 255 로 남았다 —
    ///         해가 가면 256 으로 보인다. 본에는 EXE 밑표 나이(30)를 적어 두었다.</item>
    /// </list>
    /// </summary>
    private static List<Row> WithFees(List<Row> rows)
    {
        if (Shipped() is not { } shipped) return rows;
        bool noFees = !rows.Any(r => r.Fee != 0);
        foreach (var r in rows)
        {
            if (shipped.People.FirstOrDefault(s => s.Id == r.Id) is not { } s) continue;
            if (noFees) r.Fee = s.Fee;
            if (r.Age == FillerAge && s.Age != FillerAge) r.Age = s.Age;
        }
        return rows;
    }

    /// <summary>
    /// 세이브에서 표를 <b>다시 굽는다</b>. 손으로 고쳐 둔 것은 이때 사라진다.
    /// 잘 되면 빈 문자열, 아니면 까닭을 돌려준다.
    /// </summary>
    public static string Bake(string savePath)
    {
        var baked = PersonFile.ReadAll(savePath);
        if (baked == null) return PersonFile.LastError;

        Write(baked, System.IO.Path.GetFileName(savePath));
        Source = System.IO.Path.GetFileName(savePath);
        Edited = true;
        Revision++;
        Changed?.Invoke();
        return "";
    }

    /// <summary>
    /// 고친 표를 적어 둔다. 창이 한 줄을 만질 때마다 부른다. 커스텀 팩이 켜져 있으면 팩에 <b>팩을 뺀 표와 다른 줄만</b> 적는다 —
    /// 업데이트로 본이 바뀌어도 팩은 고친 줄만 덮는다.
    /// </summary>
    public void Save()
    {
        if (TableCache.PackFolder != null)
        {
            var under = OpenBase(null).People.ToDictionary(r => r.Id);
            var changed = _rows.Where(r => !under.TryGetValue(r.Id, out var b) || !SameRow(b, r)).ToList();
            if (changed.Count == 0) TableCache.DeletePack(CacheName);
            else TableCache.WritePack(CacheName, new TableCache.Cached<Snapshot>(
                     $"{changed.Count}명", new Snapshot(changed, Year), "커스텀 팩", Shape));
            InPack = changed.Count > 0;
            Revision++;
            Changed?.Invoke();
            return;
        }

        Write(_rows, Source.Length > 0 ? Source : "고친 것");
        Edited = true;
        Revision++;
        Changed?.Invoke();
    }

    /// <summary>두 줄이 칸 하나 안 다르고 같은지(이름 · 능력 · 기술 · 언어까지).</summary>
    private static bool SameRow(Row a, Row b) =>
        System.Text.Json.JsonSerializer.Serialize(a) == System.Text.Json.JsonSerializer.Serialize(b);

    /// <summary>
    /// 표를 들고 있는 쪽이 다시 읽게 한다 — 켠 커스텀 팩이 바뀌었을 때(<see cref="CustomPacks.Use"/>).
    /// </summary>
    public static void Reload()
    {
        Revision++;
        Changed?.Invoke();
    }

    /// <summary>
    /// 고쳐 둔 것을 지운다 — 다음에 열 때 같이 깔린 본으로 돌아간다. 커스텀 팩이 켜져 있으면 팩의 인물 줄만 지운다.
    /// </summary>
    public static void Forget()
    {
        if (TableCache.PackFolder != null)
        {
            TableCache.DeletePack(CacheName);
            InPack = false;
            Revision++;
            Changed?.Invoke();
            return;
        }
        try
        {
            string path = TableCache.BasePathFor(CacheName);
            if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            LastError = ex.Message;
            return;
        }
        Edited = false;
        Revision++;
        Changed?.Invoke();
    }

    private static void Write(List<Row> rows, string source) =>
        TableCache.WriteBase(CacheName, new TableCache.Cached<Snapshot>(
            $"{rows.Count}명", new Snapshot(rows), source, Shape));
}
