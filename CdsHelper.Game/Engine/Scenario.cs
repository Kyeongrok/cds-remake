using System.IO;
using CdsHelper.Game.Engine.Disev;
using CdsHelper.Game.Local.Helpers;
using CdsHelper.Support.Local.Helpers;
using CdsHelper.Game.Local.Settings;

namespace CdsHelper.Game.Engine;

/// <summary>
/// 손으로 지은 시나리오 한 편 — 미리 만든 주인공 한 사람과 그 사람이 드는 이야기 책.
/// </summary>
/// <remarks>
/// 원본에 없는 것이다. 초심자용 주인공 둘(<see cref="Beginner"/>)과 같은 길로 앉히되, 사람과 책을 표
/// (<c>exe-tables/시나리오목록.json</c>)에서 읽는다. 책은 <see cref="DisevBook"/> 이 다루는 대본 책 그대로라
/// 대본 편집기로 장면을 짓는다. 모드 「시나리오 모드」를 켜야 NEW GAME 차림표에 나온다.
/// </remarks>
/// <param name="Book">이야기 책 이름 — <c>exe-tables/{Book}.json</c> 에 적힌다.</param>
/// <param name="Title">차림표에 뜨는 제목.</param>
/// <param name="Abilities">능력 여섯(체력 · 지력 · 무력 · 매력 · 운 · 신앙심).</param>
/// <param name="Skills">기능 열셋(<see cref="Support.Local.Models.Skill.Names"/> 차례).</param>
/// <param name="Tongues">언어 여섯(<see cref="Support.Local.Models.Skill.Languages"/> 차례).</param>
/// <param name="Nation">나라 표의 번호 — 고르는 둘(0 · 1)만이 아니라 어느 나라든 된다.</param>
/// <param name="HomeCity">시작 도시이자 모항. -1 이면 그 나라의 수도다.</param>
/// <param name="HomeX">자택 건물 상자의 왼쪽 위(도시 그림 좌표) — 그 도시에 자택이 없을 때 그림 위에 올린다.</param>
/// <param name="Ship">처음부터 가진 배의 선체 번호(0 코구 · 1 카라벨 …). -1 이면 배 없이 시작한다.</param>
/// <param name="Crew">처음 태운 선원 수. 배가 있어야 뜻이 있고, 배 정원으로 잘린다.</param>
/// <param name="StartYear">게임을 시작하는 해. 0 이면 여느 판처럼 1480년 1월 1일이다(원본에 없는 칸).</param>
/// <param name="StartMonth">시작 달.</param>
/// <param name="StartDay">시작 날.</param>
/// <param name="Id">
/// 고유 번호(GUID 32자) — 내보낸 파일에 실려 PC 를 건너가도 그대로다. 같은 파일을 다시 불러오면 이것으로 이미 있는 줄을 찾아
/// 갈아 끼운다. 예전에 지은 줄은 비어 있다가 내보낼 때 생긴다.
/// </param>
public sealed record Scenario(
    string Book, string Title, string Given, string Family,
    int BirthYear, int Month, int Day, int Face, int Nation, int Blood, int Job,
    int[] Abilities, int[] Skills, int[] Tongues, int Gold, int Fame,
    int HomeCity = -1, int HomeX = Scenarios.DefaultHomeX, int HomeY = Scenarios.DefaultHomeY,
    int Ship = -1, int Crew = 0, int StartYear = 0, int StartMonth = 1, int StartDay = 1, string? Id = null)
{
    /// <summary>앉힐 주인공 — 초심자용 주인공과 같은 모양이다.</summary>
    public Beginner.Hero Hero => new(Given, Family, BirthYear, Month, Day, Face, Nation, Blood, Job,
                                     Abilities, Skills, Tongues, Gold, Book);
}

/// <summary>
/// 시나리오 표 — 앱에 싣는 것(<c>exe-tables/시나리오목록.json</c>)과 사람이 지은 · 불러온 것(<see cref="UserFolder"/>) 두 층이다.
/// </summary>
/// <remarks>
/// 예전에는 둘 다 설치 폴더(<c>…\current\exe-tables</c>)에 적어, 업데이트가 그 폴더를 갈아 끼우면 불러온 시나리오가 목록과 책째
/// 사라졌다(제보). 이제 사람의 줄과 책은 <c>%APPDATA%\CdsHelper\scenarios</c> 에 적고, 켤 때 앱에 싣는 목록 뒤에 붙여 읽는다.
/// 책 이름(<see cref="Scenario.Book"/>)은 세이브의 이야기 진행(StoryProgress)이 열쇠로 쓰므로 한 번 정하면 안 바꾼다 —
/// 새로 짓는 책은 <c>scn-</c> + 고유 번호라 앱에 싣는 시나리오가 늘어도 안 겹친다.
/// </remarks>
public static class Scenarios
{
    /// <summary>적어 둘 파일 이름.</summary>
    private const string CacheName = "시나리오목록";

    /// <summary>새로 짓는 책 이름의 머리 — 뒤에 고유 번호가 붙는다. 예전 책은 <c>시나리오책N</c> 이다.</summary>
    private const string BookPrefix = "scn-";

    /// <summary>JSON 으로 적어 두는 알맹이. <c>Nations</c> 는 시나리오가 들고 오는 나라(원본 나라 표 뒤에 붙는다)다.</summary>
    internal sealed record Snapshot(List<Scenario> Scenarios, List<NationTable.Nation>? Nations = null);

    /// <summary>사람이 지은 · 불러온 시나리오의 자리 — 목록(<c>scenarios.json</c>)과 책이 함께 산다.</summary>
    public static string UserFolder => UserDataFolder.Combine("scenarios");

    private static string UserListPath => Path.Combine(UserFolder, "scenarios.json");

    private static readonly System.Text.Json.JsonSerializerOptions Pretty = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static Snapshot? _shipped;
    private static Snapshot? _user;

    /// <summary>사용자 층의 책 이름 — 표에 아직 안 적은 새 책도 든다(<see cref="MarkUser"/>).</summary>
    private static HashSet<string>? _userBooks;

    /// <summary>앱에 싣는 층(설치 폴더 · 개발 중엔 저장소).</summary>
    private static Snapshot Shipped => _shipped ??= TableCache.Read<Snapshot>(CacheName)?.Data ?? new Snapshot([], []);

    /// <summary>사용자 층 — 파일을 바로 읽는다(TableCache 를 거치면 책 자리 고르기가 다시 이리로 와 돈다).</summary>
    private static Snapshot User
    {
        get
        {
            if (_user != null) return _user;
            try
            {
                if (File.Exists(UserListPath))
                    _user = System.Text.Json.JsonSerializer.Deserialize<TableCache.Cached<Snapshot>>(File.ReadAllText(UserListPath))?.Data;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException
                                          or NullReferenceException or NotSupportedException) { }
            return _user ??= new Snapshot([], []);
        }
    }

    private static HashSet<string> UserBooks => _userBooks ??= [.. User.Scenarios.Select(s => s.Book)];

    /// <summary>
    /// 시나리오가 들고 오는 나라 — 원본 나라 표(0~77) 뒤에 붙는다(<see cref="Table.NationTable.Find"/>).
    /// 루터파처럼 원본에 없는 나라를 대본이 주인공의 나라로 삼을 때 쓴다. 앱에 실은 나라가 먼저다.
    /// </summary>
    public static IReadOnlyList<NationTable.Nation> ExtraNations
    {
        get
        {
            var shipped = Shipped.Nations ?? [];
            return [.. shipped, .. (User.Nations ?? []).Where(n => shipped.All(m => m.Id != n.Id))];
        }
    }

    /// <summary>지어 둔 시나리오 전부 — 앱에 싣는 것 뒤에 사람의 것. 같은 책 이름이면 사람의 것이 이긴다.</summary>
    public static IReadOnlyList<Scenario> All
    {
        get
        {
            var user = User.Scenarios.Where(Sound).ToList();
            return [.. Shipped.Scenarios.Where(Sound).Where(s => !UserBooks.Contains(s.Book)), .. user];
        }
    }

    /// <summary>사람이 지은 · 불러온 시나리오의 책인지.</summary>
    public static bool IsUserBook(string? book) => book != null && UserBooks.Contains(book);

    /// <summary>사람의 시나리오 책이면 그 파일 자리, 아니면 null — <see cref="TableCache"/> 가 책을 읽고 적을 자리를 고를 때 묻는다.</summary>
    public static string? UserBookPath(string name) =>
        IsUserBook(name) ? Path.Combine(UserFolder, TableCache.FileNameOf(name) + ".json") : null;

    /// <summary>
    /// 그 책을 사용자 층으로 정한다 — 책 파일을 적기 <b>전에</b> 불러야 사용자 폴더에 적힌다. 줄은 <see cref="Save"/> 때 사용자 목록에 간다.
    /// </summary>
    public static void MarkUser(string book) => UserBooks.Add(book);

    /// <summary>새 시나리오를 사용자 층에 지을지 — 깐 게임이면 그렇다. 개발 중(저장소)엔 앱에 실을 것을 짓는 것이라 저장소에 적는다.</summary>
    public static bool NewGoesToUser => TableCache.Installed;

    /// <summary>새 고유 번호.</summary>
    public static string NewId() => Guid.NewGuid().ToString("N");

    /// <summary>그 고유 번호로 짓는 책 이름 — 앞 열두 자만 쓴다(파일 이름이 너무 길지 않게).</summary>
    public static string BookFor(string id) => BookPrefix + id[..Math.Min(12, id.Length)];

    /// <summary>그 책 이름을 이미 누가 쓰는지 — 두 층의 표와 두 자리의 파일을 다 본다.</summary>
    public static bool BookTaken(string book) =>
        Shipped.Scenarios.Any(s => s.Book == book) || User.Scenarios.Any(s => s.Book == book)
        || File.Exists(Path.Combine(TableCache.Folder, TableCache.FileNameOf(book) + ".json"))
        || File.Exists(Path.Combine(UserFolder, TableCache.FileNameOf(book) + ".json"));

    /// <summary>사람이 지은 · 불러온 시나리오만.</summary>
    public static IReadOnlyList<Scenario> UserScenarios => User.Scenarios;

    /// <summary>자택 자리를 안 골랐을 때의 밑값 — 그림 가운데쯤이다.</summary>
    public const int DefaultHomeX = 152, DefaultHomeY = 120;

    /// <summary>
    /// 그 도시에 시나리오가 올린 자택 자리(건물 상자의 왼쪽 위). 그 도시를 본거지로 삼은 시나리오가 없으면 null.
    /// </summary>
    /// <remarks>
    /// 원본 건물 표에는 자택이 리스본 · 세비야에만 있다. 다른 도시를 본거지로 삼으면 건물 줄을 하나 지어 얹고
    /// (<see cref="Local.Helpers.CityBuildingTable.InCity"/>), 그림은 도시 그림 위에 따로 올린다(<see cref="Local.Helpers.BuildingSprites.Home"/>).
    /// 자택은 모항에서만 서므로(CityPicView.Standing) 다른 주인공에게는 안 보인다.
    /// </remarks>
    public static (int X, int Y)? HomeSpot(int cityId)
    {
        if (cityId < 0) return null;
        foreach (var s in All)
            if (s.HomeCity == cityId) return (s.HomeX, s.HomeY);
        // 파워업키트의 제노바 · 잉글랜드 국적은 수도에 자택이 선다 — 도시 그림의 빈 풀밭 · 빈터를 골랐다.
        // 제노바는 총독부 · 교역소 · 조선소 사이 빈터다(요청) — 처음 둔 오른쪽 풀밭(272,113)은 시가지에서 너무 멀었다.
        // 누르는 판(상자 가운데 절반)이 조선소 판과 귀퉁이만 조금 겹친다.
        // 파리는 왕궁 「망명」(Engine.Town.Exile)으로 프랑스에 가면 자택이 선다 — 그림 오른쪽 위, 돔 지붕 건물 오른쪽의 빈 풀밭이다(누르는 판이 다른 건물과 안 겹친다).
        // 전에는 자리가 없어 프랑스로 망명해도 자택이 안 섰다(제보).
        return cityId switch
        {
            GenoaCity => (34, 177),
            LondonCity => (262, 173),
            ParisCity => (282, 95),
            // 나소는 해적 공화국에 가담하면 모항이 된다(Town.Piracy) — 그림 왼쪽 숲(빌려 쓰는 아바나 그림의 술집 · 원주민과 안 겹친다).
            Town.Piracy.Haven => (20, 100),
            _ => null,
        };
    }

    /// <summary>제노바 · 런던 · 파리의 도시 번호 — 파워업키트 국적의 수도와 망명을 받는 왕궁 도시다.</summary>
    private const int GenoaCity = 28, LondonCity = 38, ParisCity = 14;

    /// <summary>모드 「시나리오 모드」를 켰는지.</summary>
    public static bool Enabled => GameSettings.ScenarioMode;

    /// <summary>그 책을 든 시나리오. 없으면 null.</summary>
    public static Scenario? Find(string? book) => book == null ? null : All.FirstOrDefault(s => s.Book == book);

    /// <summary>시나리오의 이야기 책인지.</summary>
    public static bool IsBook(string? book) => Find(book) != null;

    /// <summary>
    /// 표를 통째로 갈아 적는다 — 줄마다 책이 사용자 층이면(<see cref="IsUserBook"/>) 사용자 목록에, 아니면 앱에 싣는 목록에 간다.
    /// </summary>
    /// <param name="userNations">불러온 시나리오가 들고 온 나라 — 사용자 목록에 더한다. null 이면 적어 둔 것을 그대로 둔다.</param>
    public static void Save(IEnumerable<Scenario> scenarios, IEnumerable<NationTable.Nation>? userNations = null)
    {
        var all = scenarios.Where(Sound).ToList();
        var shipped = all.Where(s => !IsUserBook(s.Book)).ToList();
        var user = all.Where(s => IsUserBook(s.Book)).ToList();

        // 앱에 싣는 층은 바뀐 때만 적는다 — 깐 게임에서 사람의 줄만 고쳤는데 설치 폴더 파일을 건드릴 까닭이 없다.
        if (!Same(shipped, Shipped.Scenarios))
        {
            _shipped = new Snapshot(shipped, Shipped.Nations ?? []);
            TableCache.Write(CacheName, new TableCache.Cached<Snapshot>("", _shipped, "손으로 지음"));
        }

        var nations = (User.Nations ?? []).ToList();
        foreach (var n in userNations ?? [])
            if (nations.All(m => m.Id != n.Id)) nations.Add(n);
        _user = new Snapshot(user, nations);
        _userBooks = [.. UserBooks.Where(b => user.Any(s => s.Book == b))];
        try
        {
            Directory.CreateDirectory(UserFolder);
            File.WriteAllText(UserListPath, System.Text.Json.JsonSerializer.Serialize(
                new TableCache.Cached<Snapshot>("", _user, "손으로 지음"), Pretty));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine($"[Scenarios] 사용자 시나리오 목록을 적지 못했습니다: {ex.Message}");
        }
    }

    /// <summary>두 목록이 같은지 — 칸에 배열이 있어 레코드 같음으로는 못 견준다.</summary>
    private static bool Same(List<Scenario> a, List<Scenario> b) =>
        System.Text.Json.JsonSerializer.Serialize(a) == System.Text.Json.JsonSerializer.Serialize(b);

    /// <summary>새 시나리오에 줄 고유 번호와 책 이름 — 책 이름은 고유 번호에서 짓는다.</summary>
    public static (string Id, string Book) NextBook()
    {
        while (true)
        {
            string id = NewId(), book = BookFor(id);
            if (!BookTaken(book)) return (id, book);
        }
    }

    /// <summary>빈 시나리오 — 능력치는 가운데 값, 기능 · 언어는 0 이다.</summary>
    public static Scenario Blank(string book, string? id = null) =>
        new(book, "새 시나리오", "이름", "성", 1456, 1, 1, Face: 0, Nation: 0, Blood: 0, Job: 0,
            Abilities: [60, 60, 60, 60, 60, 60],
            Skills: new int[Support.Local.Models.Skill.Names.Length],
            Tongues: new int[Support.Local.Models.Skill.Languages.Length],
            Gold: 5000, Fame: Beginner.Fame) { Id = id };

    /// <summary>앉혀도 터지지 않을 줄인지 — 손으로 고친 파일이 어긋났을 때를 거른다.</summary>
    private static bool Sound(Scenario s) =>
        !string.IsNullOrWhiteSpace(s.Book) && s.Abilities is { Length: 6 } && s.Skills != null && s.Tongues != null
        // 직업은 새 게임에서 고르는 넷(Job.Choosable)이 아니라 표 전부로 본다 — 루터는 원본에 없는 학생(8)이다.
        && s.Nation >= 0 && s.Job >= 0 && s.Job < Support.Local.Models.Job.All.Length && s.Month is >= 1 and <= 12 && s.Day is >= 1 and <= 31;
}
