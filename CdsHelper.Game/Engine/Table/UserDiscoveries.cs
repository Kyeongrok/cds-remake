using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Media.Imaging;
using CdsHelper.Game.Engine.Disev;
using CdsHelper.Support.Local.Helpers;

namespace CdsHelper.Game.Local.Helpers;

/// <summary>
/// 사람이 지어 넣은 발견물 — 원본에 없는 것이다. 앱과 함께 실리는 표(<c>exe-tables/*-고친것.json</c>)에 섞지 않고
/// <c>%APPDATA%\CdsHelper\discoveries\{UUID}</c> 에 한 벌씩 두었다가 표를 읽을 때 얹는다 — 업데이트해도 남는다.
/// </summary>
/// <remarks>
/// 한 벌은 발견물 줄 · 힌트 · 술집 소문 · 책 · 설명 · 발견 장면 · 그림 · 출처를 다 든다. 번호는 들고 다니지 않는다.
/// 장면이 주는 사람이 지은 아이템(<see cref="UserItems"/>)은 UUID 로 가리키고, 내보낼 때 파일에 함께 담는다.
/// <code>
///   신분     UUID — 지을 때 한 번 정하고 안 바뀐다. 같은 UUID 를 또 불러오면 새 판으로 덮는다
///   번호     발견물 · 일련번호 · 힌트 · 그림 번호를 UUID 로 셈해 2000~9999 에서 받는다(겹치면 다음 칸)
///            — 셈이 같아 PC 가 달라도 거의 늘 같은 번호라, 세이브를 옮겨도 찾은 기록이 맞는다
///   장면     대사 줄(Lines)로 짓고 발견 대본 파트로 굽는다. 대본 속 「이 발견물」 · 「이 그림」은 -1 로 적어 두고 구울 때 번호를 넣는다
/// </code>
/// 모드 「추가 발견물」을 켰을 때만 낸다(원본에 없던 줄과 같다).
/// </remarks>
public static class UserDiscoveries
{
    /// <summary>번호를 받는 구간 — 앱에 실린 추가 발견물(274~)과 원본 번호들보다 한참 위다.</summary>
    public const int NumberBase = 2000, NumberEnd = 9999;

    /// <summary>
    /// 파일 모양 판. 2 부터 라이선스 · 잠금이 든다 — 잠금을 모르는 옛 판이 잠긴 발견물을 고치지 못하게 올렸다.
    /// 3 은 장면이 사람이 지은 아이템(UUID)을 주는 것 — 그런 발견물만 3 으로 적어(<see cref="VersionOf"/>), 아이템을 모르는 옛 판은
    /// 그것만 못 불러오고 나머지는 그대로 불러온다. 4 는 함대와의 해전(<see cref="SeaTerms"/>)이나 일기토(<see cref="DuelTerms"/>) —
    /// 모르는 옛 판은 크라켄으로 읽거나 싸움 없이 지나가므로 막는다.
    /// </summary>
    public const int FormatVersion = 4;

    /// <summary>사람이 지은 아이템을 주는 판.</summary>
    private const int ItemVersion = 3;

    /// <summary>아이템 없이 적는 판 — 옛 판 앱도 불러온다.</summary>
    private const int PlainVersion = 2;

    /// <summary>그 발견물을 적을 판 — 함대와의 해전이나 일기토가 있으면 4, 사람이 지은 아이템을 주면 3, 아니면 2.</summary>
    public static int VersionOf(Entry e) =>
        SeaTerms.AnyFleet(e.Lines) || (e.Lines ?? []).Any(x => x.Kind == "duel") ? FormatVersion : ItemRefs(e).Any() ? ItemVersion : PlainVersion;

    /// <summary>장면이 가리키는 사람이 지은 아이템들의 UUID(겹치지 않게).</summary>
    public static IEnumerable<string> ItemRefs(Entry e) =>
        (e.Lines ?? []).Where(x => x.Kind == "item" && UserItems.IsReference(x.Text)).Select(x => x.Text.Trim()).Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 발견하면 주는 아이템(발견물 줄의 <see cref="DiscoveryTable.Record.ItemId"/>) — 장면에서 「[놓쳤을 때]」 앞의 첫 「[아이템]」 줄이
    /// 사람이 지은 아이템이면 그 번호다. 원본 발견물 아이템처럼 발견하면 소지품 일람에 비치고 발표할 때 들어온다. 없으면 -1.
    /// </summary>
    /// <remarks>
    /// 앱에 실린 아이템 줄은 예전처럼 보여 주기만 한다 — 발견물 아이템으로 걸면 원본 대본이 같은 아이템을 주는 자리(05 05)가 막힌다.
    /// </remarks>
    public static int GivenItem(Entry e)
    {
        foreach (var line in e.Lines ?? [])
        {
            if (line.Kind == "lose") break;
            if (line.Kind == "item" && UserItems.IsReference(line.Text)) return UserItems.Resolve(line.Text) ?? -1;
        }
        return -1;
    }

    /// <summary>고를 수 있는 라이선스 — 크리에이티브 커먼즈.</summary>
    public static readonly string[] Licenses =
        ["CC BY-SA 4.0", "CC BY 4.0", "CC BY-NC 4.0", "CC BY-NC-SA 4.0", "CC0 1.0"];

    /// <summary>처음 고른 라이선스 — 위키백과 글(CC BY-SA)을 바탕으로 쓰는 일이 많아 그것과 맞춘다.</summary>
    public const string DefaultLicense = "CC BY-SA 4.0";

    /// <summary>장면 한 줄.</summary>
    /// <param name="Kind">
    /// 「say」 대사 · 「picture」 발견물 그림 · 「movie」 발견물 동영상 · 「found」 효과음과 「~을 발견했다！」, 발견 처리 ·
    /// 「battle」 바다 괴물이나 함대와 해전(<see cref="SeaTerms"/>) ·
    /// 「land」 인물이 이끄는 무리와 육상전(<see cref="LandTerms"/>) ·
    /// 「duel」 인물과 일기토(<see cref="DuelTerms"/>) ·
    /// 「minigame」 미니게임 한 판(<see cref="MinigameOf"/>) — 싸움처럼 이기면 아래 줄, 지면 「lose」 아래로 간다 ·
    /// 「lose」 싸움 · 미니게임에서 지거나 놓쳤을 때의 갈래가 여기서부터다 · 「item」 아이템을 준다(글이 아이템 번호) · 「gameover」 게임 오버 ·
    /// 「sound」 효과음을 낸다(글이 WAVES.CDS 파트 번호, <see cref="SoundPart"/>).
    /// </param>
    /// <param name="Speaker">대사 화자(부관 · 감찰관 · 항해사 …). 비우면 화자 없는 글.</param>
    /// <param name="Face">
    /// 화자 초상화 — 「m123」(남자 얼굴 123) · 「f45」(여자 얼굴 45). 있으면 그 얼굴로 서고 화자 이름이 대사 창 제목이 된다
    /// (인물 표에 없는 화자 — 아이누 촌장 따위). 비우면 화자 이름으로 얼굴을 찾는다(요청).
    /// </param>
    public sealed record SceneLine(string Kind, string? Speaker = null, string Text = "", string? Face = null);

    /// <summary>대사 줄을 칸에 보일 글로 — 「화자(남 123): 대사」 · 「화자: 대사」 · 「대사」.</summary>
    public static string SpokenText(SceneLine line)
    {
        string who = string.IsNullOrWhiteSpace(line.Speaker) ? "" : line.Speaker.Trim();
        if (FaceOf(line.Face) is var (female, id)) return $"{who}({(female ? "여" : "남")} {id}): {line.Text}";
        return who.Length > 0 ? $"{who}: {line.Text}" : line.Text;
    }

    private static readonly System.Text.RegularExpressions.Regex FacedLine =
        new(@"^(?<who>[^:：]{0,24}?)\s*\(\s*(?<sex>남|여|男|女|m|f)\s*(?<id>\d{1,5})\s*\)\s*[:：]\s*(?<text>.*)$");

    /// <summary>
    /// 칸의 글 한 줄을 대사 줄로 — 「화자(남 123): 대사」면 초상화까지(화자 이름에 띄어쓰기가 있어도 된다),
    /// 「화자: 대사」면 화자(12자 안, 띄어쓰기 없이), 아니면 해설.
    /// </summary>
    public static SceneLine ParseSpoken(string kind, string s)
    {
        if (FacedLine.Match(s) is { Success: true } m)
        {
            string sex = m.Groups["sex"].Value;
            string who = m.Groups["who"].Value.Trim();
            return new(kind, who.Length > 0 ? who : null, m.Groups["text"].Value.Trim(),
                       $"{(sex is "여" or "女" or "f" ? 'f' : 'm')}{int.Parse(m.Groups["id"].Value)}");
        }
        if (s.IndexOf(':') is var at and > 0 and <= 12 && !s[..at].Contains(' '))
            return new(kind, s[..at].Trim(), s[(at + 1)..].Trim());
        return new(kind, null, s);
    }

    /// <summary>「m123」 · 「f45」 를 (여자인지, 번호)로. 못 읽으면 null.</summary>
    public static (bool Female, int Id)? FaceOf(string? face) =>
        face is { Length: >= 2 } && face[0] is 'm' or 'f' && int.TryParse(face[1..], out int id) && id >= 0
            ? (face[0] == 'f', id) : null;

    /// <summary>
    /// 대사 줄 하나(00 0A Say)의 JSON — 커스텀 발견물 · 추가 퀘스트가 함께 쓴다. 초상화를 골랐으면 얼굴 태그로,
    /// 아니면 아는 화자(부관 · 시설 따위)면 화자로, 모르는 화자면 「화자: 대사」 글로 낸다(얼굴 없이 — 예전 그대로).
    /// </summary>
    public static JsonObject SayLine(string text, string? speaker, string? face = null)
    {
        var args = new JsonObject();
        string? who = string.IsNullOrWhiteSpace(speaker) ? null : speaker.Trim();
        if (FaceOf(face) is var (female, id))
        {
            args["Face"] = id;
            args["Female"] = female;
            if (who != null) args["Name"] = who;
        }
        else if (who != null && DisevTree.SpeakerTagOf(who) != null) args["Speaker"] = who;
        else if (who != null) text = $"{who}: {text}";
        args["Text"] = text;
        return new JsonObject { ["OpCode"] = "00 0A", ["Call"] = "Say", ["Args"] = args };
    }

    /// <summary>사람이 지은 발견물 한 벌 — 번호 없이 들고 다니는 모양.</summary>
    /// <param name="Category">발견물 갈래(<see cref="DiscoveryTable.CategoryNames"/>).</param>
    /// <param name="X1">세계 지도 칸 범위.</param>
    /// <param name="Chance">발견 확률 분모 — 1 이면 늘, 3 이면 세 번에 한 번.</param>
    /// <param name="Book">힌트를 실을 책 제목(박물지 따위). 비우면 책에 안 싣는다.</param>
    /// <param name="RumorCities">옛 모양의 소문 도시(한 벌뿐이던 때). 이제는 <paramref name="Rumors"/> 첫 벌을 옛 판이 읽게 베껴 적는다.</param>
    /// <param name="RumorText">옛 모양의 소문 글 — <paramref name="RumorCities"/> 와 같다.</param>
    /// <param name="Credit">그림 · 글의 출처와 라이선스.</param>
    /// <param name="Rumors">
    /// 술집 소문 여러 벌 — 원본 소문 표처럼 한 발견물에 도시마다 다른 글을 둔다. 없는(null) 옛 파일은
    /// <paramref name="RumorCities"/> · <paramref name="RumorText"/> 한 벌로 읽는다(<see cref="RumorsOf"/>).
    /// </param>
    public sealed record Entry(
        string Uuid, string Name, int Category, int Reward, bool OnLand, bool OpenAtStart,
        int X1, int Y1, int X2, int Y2,
        string HintName, int HintGrade, int HintCategory, int HintFunds, int HintDeadline, string HintText,
        int[] RumorCities, string RumorText, string Book, string Description,
        int Chance, List<SceneLine> Lines, string Credit = "", string Author = "", int Version = FormatVersion,
        string License = DefaultLicense, string Lock = "", bool HasHint = true, List<RumorEntry>? Rumors = null,
        string BookId = "",
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        List<Support.Local.Models.Fleet>? Fleets = null);

    // Fleets: 「[해전]」 줄이 쓰는 사람이 지은 함대 — 저장할 때 베껴 담는다(SeaTerms.Embed). 받은 PC 에 그 함대가 없어도 싸울 수 있다.

    // BookId: 힌트를 실을 책이 사람이 더한 책이면 그 책의 고유 번호(BookTable.Book.Uuid) — 제목은 보이는 이름일 뿐이고
    // 이것으로 잇는다(책 이름을 고쳐도, 다른 PC 로 불러가도 이어진다). 원본 책이거나 예전에 지은 것은 비어 있고 제목으로 잇는다.

    /// <summary>술집 소문 한 벌 — 들려줄 도시(넷까지, <see cref="RumorTable.CitySlots"/>)와 그 도시들에서 들려줄 글.</summary>
    public sealed record RumorEntry(int[] Cities, string Text);

    /// <summary>
    /// 그 발견물의 소문들 — 새 모양(<see cref="Entry.Rumors"/>)이 있으면 그것, 없으면 옛 모양(소문 도시 · 소문 글 한 벌)을
    /// 한 벌로 바꾼다. 옛 모양이 비었으면 빈 목록이다.
    /// </summary>
    public static IReadOnlyList<RumorEntry> RumorsOf(Entry e)
    {
        if (e.Rumors != null)
            return [.. e.Rumors.Where(r => r != null).Select(r => new RumorEntry(r.Cities ?? [], r.Text ?? ""))];
        int[] cities = e.RumorCities ?? [];
        string text = e.RumorText ?? "";
        return cities.Length == 0 && text.Length == 0 ? [] : [new RumorEntry(cities, text)];
    }

    /// <summary>
    /// 적을 모양으로 — 소문을 <see cref="Entry.Rumors"/> 에 두고, 옛 칸(소문 도시 · 소문 글)에는 첫 벌을 베껴 둔다.
    /// 옛 판 앱이 이 파일을 불러와도 첫 소문은 나오게.
    /// </summary>
    public static Entry Normalized(Entry e)
    {
        var rumors = RumorsOf(e).ToList();
        return e with
        {
            Rumors = rumors,
            RumorCities = rumors.Count > 0 ? rumors[0].Cities : [],
            RumorText = rumors.Count > 0 ? rumors[0].Text : "",
        };
    }

    /// <summary>
    /// 소문 한 벌의 열쇠(<see cref="RumorTable.Rumor.Id"/>) — 첫 벌은 예전처럼 발견물 UUID 그대로, 둘째부터는 「UUID#1」 · 「UUID#2」다.
    /// </summary>
    public static string RumorId(string uuid, int index) => index == 0 ? uuid : $"{uuid}#{index}";

    /// <summary>
    /// 장면의 「[해전] 이름」이 덤빌 수 있는 바다 괴물 — 인물 표 뒤쪽의 괴물 자리다(<see cref="Engine.Sea.EnemyFleet"/>).
    /// 원본 크라켄 발견(파트 197)이 <c>0D 0D 271</c> 로 덤비는 것과 같다.
    /// </summary>
    /// <summary>
    /// 「[육상전]」 줄의 글을 푼다 — 「아테네의 장군 상대 100~139 아군 70 그림 3」. 앞은 인물 이름(또는 번호)이고, 뒤는 고를 수 있는
    /// 「상대 병력」(수 하나나 a~b) · 「아군 병력」(그 수로 맞춘다) · 「일기토 그림 벌」(0~6)이다. 인물을 못 찾으면 Person 이 -1.
    /// </summary>
    /// <remarks>원본 파르테논(파트 23)이 <c>26 0F 3</c> · <c>26 1C 2=70</c> · <c>26 1C 16=100~139</c> 뒤에 <c>2F 0D 206</c> 로 싸운다.</remarks>
    public static (int Person, string Name, int FoeFrom, int FoeTo, int Ours, int DuelSet) LandTerms(string text)
    {
        var m = System.Text.RegularExpressions.Regex.Match(text.Trim(),
            @"^(?<who>.+?)(?:\s+상대\s+(?<f1>\d+)(?:\s*~\s*(?<f2>\d+))?)?(?:\s+아군\s+(?<our>\d+))?(?:\s+그림\s+(?<set>\d+))?\s*$");
        string who = m.Success ? m.Groups["who"].Value.Trim() : text.Trim();
        int person = int.TryParse(who, out int n) ? n
            : PersonTable.Open()?.FindByName(who)?.Id ?? -1;
        int Int(string group, int fallback) => m.Success && m.Groups[group].Success ? int.Parse(m.Groups[group].Value) : fallback;
        int from = Int("f1", -1), to = Int("f2", from);
        return (person, who, from, Math.Max(from, to), Int("our", -1), Int("set", -1));
    }

    public static readonly (string Name, int Person)[] Monsters =
    [
        ("크라켄", Engine.Sea.EnemyFleet.Kraken), ("시서펜트", Engine.Sea.EnemyFleet.SeaSerpent),
        ("식인상어", Engine.Sea.EnemyFleet.ManEater), ("맨터", Engine.Sea.EnemyFleet.Manta),
    ];

    /// <summary>장면 「[효과음]」 줄에 쓸 수 있는 효과음 수 — WAVES.CDS 파트 0~49.</summary>
    public const int SoundParts = 50;

    /// <summary>
    /// 「[효과음]」 줄의 글을 파트 번호로 — 앞의 수만 읽는다(창은 「2 총격」처럼 라벨을 뒤에 붙여 보인다).
    /// 수로 시작하지 않거나 0~49 를 벗어나면 null.
    /// </summary>
    public static int? SoundPart(string text)
    {
        var m = System.Text.RegularExpressions.Regex.Match(text.Trim(), @"^\d+");
        return m.Success && int.TryParse(m.Value, out int part) && part >= 0 && part < SoundParts ? part : null;
    }

    /// <summary>이기고 지는 것이 갈리는 줄인지 — 해전 · 육상전 · 일기토 · 미니게임. 장면에 하나만 둘 수 있다.</summary>
    public static bool IsContest(SceneLine line) => line.Kind is "battle" or "land" or "duel" or "minigame";

    /// <summary>
    /// 「[미니게임]」 줄의 글을 푼다 — 「낚시 게임」 · 「발라몬의 탑 퍼즐 6장」. 이름(띄어쓰기는 안 본다)이나 번호(0~6)로 적고,
    /// 발라몬의 탑만 뒤에 판자 수(4~8)를 붙일 수 있다. 판자 수를 비우면 0(할 때마다 굴린다)이다. 어긋나면 null.
    /// </summary>
    public static (DisevMinigame Game, int Planks)? MinigameOf(string text)
    {
        string s = text.Replace(" ", "").Trim();
        foreach (var game in Enum.GetValues<DisevMinigame>())
        {
            string title = DisevMinigameExtensions.Title(game).Replace(" ", "");
            if (s == title || s == $"{(int)game}") return (game, 0);
            if (game != DisevMinigame.Tower || !s.StartsWith(title)) continue;
            return int.TryParse(s[title.Length..].TrimEnd('장'), out int planks)
                   && planks >= CdsHelper.Support.Local.Models.TowerPuzzle.LeastPlanks && planks <= CdsHelper.Support.Local.Models.TowerPuzzle.MostPlanks
                ? (game, planks) : null;
        }
        return null;
    }

    /// <summary>날짜 경과 줄에 둘 수 있는 가장 긴 날수.</summary>
    public const int MaxDays = 365;

    /// <summary>
    /// 「[날짜 경과]」 줄의 날수 — 「5」 면 5일, 「5~9」 면 5~9일 가운데 굴린다(「일」은 붙여도 된다). 어긋나면 null.
    /// </summary>
    public static (int From, int To)? DaysRange(string text)
    {
        var m = System.Text.RegularExpressions.Regex.Match(text.Trim(), @"^(\d+)\s*일?\s*(?:[~\-]\s*(\d+)\s*일?)?$");
        if (!m.Success || !int.TryParse(m.Groups[1].Value, out int from)) return null;
        int to = m.Groups[2].Success && int.TryParse(m.Groups[2].Value, out int t) ? t : from;
        if (to < from) (from, to) = (to, from);
        return from >= 1 && to <= MaxDays ? (from, to) : null;
    }

    /// <summary>잠겼는지 — 비밀번호를 걸어 두면 그것을 모르는 사람은 불러와도 고치지 못한다.</summary>
    public static bool IsLocked(Entry entry) => entry.Lock.Length > 0;

    /// <summary>
    /// 비밀번호로 잠금 값을 짓는다 — <c>sha256:소금:해시</c>. 비밀번호는 적지 않는다.
    /// </summary>
    /// <remarks>
    /// 파일을 손으로 열어 이 칸을 지우면 풀린다 — 막는 것은 창에서 고치는 것뿐이다. 남의 것을 실수로 고쳐 같은 UUID 로
    /// 퍼뜨리는 일을 막으려는 것이지 암호가 아니다.
    /// </remarks>
    public static string LockOf(string password)
    {
        string salt = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
        return $"sha256:{salt}:{Hash(salt, password)}";
    }

    /// <summary>그 비밀번호가 잠금과 맞는지. 잠기지 않았으면 늘 참이다.</summary>
    public static bool Unlocks(Entry entry, string password)
    {
        if (!IsLocked(entry)) return true;
        var parts = entry.Lock.Split(':');
        return parts.Length == 3 && parts[0] == "sha256" && parts[2] == Hash(parts[1], password);
    }

    private static string Hash(string salt, string password) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(salt + "\n" + password)));

    /// <summary>예제의 UUID — 목록 맨 위에 「(예제) 돌묵상어」로 서고, 적거나 내보낼 수 없다.</summary>
    public const string ExampleUuid = "example-basking-shark";

    /// <summary>둘째 예제 — 아테나의 시련으로 육상전을 치르는 파르테논 신전.</summary>
    public const string ParthenonUuid = "example-parthenon";

    /// <summary>
    /// 예제들과 그 그림 번호 · 원본 동영상 번호(없으면 -1). 목록 맨 위에 이 차례로 선다. 파르테논은 원본 동영상 2 번
    /// (<c>I02_0000</c>, <see cref="UI.Views.DiscoveryDialog.MovieOf"/>)을 튼다.
    /// </summary>
    public static IReadOnlyList<(Entry Entry, int Picture, int Movie)> Examples =>
        [(Example, ExamplePicture, -1), (ParthenonExample, -1, 2)];

    /// <summary>그 UUID 의 예제. 예제가 아니면 null.</summary>
    public static (Entry Entry, int Picture, int Movie)? ExampleOf(string uuid) =>
        Examples.FirstOrDefault(x => x.Entry.Uuid == uuid) is { Entry: not null } hit ? hit : null;

    /// <summary>
    /// 파르테논 신전 예제 — 원본 발견물 23 을 이 창의 칸 모양으로 옮긴 것. 힌트(그리스 이야기)를 받아 아테네의 아크로폴리스에
    /// 오르면 아테나가 시련을 걸어 육상전을 치르고, 지면 게임 오버다. 장면은 <c>발견이벤트.json</c> 파트 23 그대로다.
    /// </summary>
    /// <remarks>
    /// 원본은 도시 아테네(72)에 들어서는 발견이라 자리가 없다 — 예제는 아테네 곁 언덕 칸을 잡았다. 동영상은 원본 슬롯 2 다.
    /// 「힌트가 없으면 길이 막혀 있다」 갈래는 이 창에서 못 적어 뺐다(힌트가 있어야 열리는 것으로 갈음한다).
    /// </remarks>
    public static Entry ParthenonExample { get; } = new(
        ParthenonUuid, "파르테논 신전", Category: 1, Reward: 12000, OnLand: true, OpenAtStart: false,
        X1: 1409, Y1: 358, X2: 1412, Y2: 360,
        HintName: "파르테논 신전", HintGrade: 1, HintCategory: 1, HintFunds: 12000, HintDeadline: 3,
        HintText: "옛날 그리스 아테네의 아크로폴리스 언덕에 솟아 있는 파르테논신전은 수호신 아테나에게 바쳐진 것이다. 그 아름다움은 그리스건축의 대표격이다.",
        RumorCities: [], RumorText: "", Rumors: [], Book: "그리스 이야기",
        Description: "아테네의 수호신 아테나를 기리는 신전. 당시의 그리스 최고 예술가를 총동원하여 기원전 432년에 완성. 장중한 도리아식 외견과 우아한 이오이아식 세부구조가 훌륭하게 조화를 이룬 그리스 건축의 최고 걸작이다.",
        Chance: 1,
        Lines:
        [
            new("movie"),
            new("found", null, "파르테논 신전을 발견했다！"),
            new("say", null, "〈여자의 목소리〉 누구세요？ 양해를 구하지 않고 신전에 들어온 자는？"),
            new("say", "감찰관", "아니， 우리는 수상한 자가···"),
            new("say", "부관", "저···그러는 당신은？"),
            new("say", null, "〈여자의 목소리〉 나는 올림포스 １２신 중의 하나인 아테나．"),
            new("say", null, "〈아테나〉 신전을 방문한 자는 시련을 받아야 합니다．"),
            new("say", null, "〈아테나〉 해내지 못했을 경우는 이곳을 나가지 못합니다．"),
            new("say", null, "＜아테나＞ 나는 싸움의 신． 당신의 지휘관으로서의 실력을 시험하겠습니다．"),
            new("land", null, "아테네의 장군 상대 100~139 아군 70 그림 3"),
            new("say", "부관", "우리가 이겼습니다！"),
            new("item", null, "4"),
            new("say", null, "이디스의 방패를 손에 넣었다！"),
            new("say", null, "〈아테나〉 오랜만에 이 시련을 극복한 자가 나타났군요． 그럼， 가십시오． 또 만날 날이 있겠지요．"),
            new("lose"),
            new("say", null, "〈아테나〉 유감입니다． 앞으로 당신도 병사의 한 사람으로서 여기를 방문하는 자들과 싸워야 됩니다 영원히···"),
            new("gameover"),
        ],
        Credit: "원본 게임 「대항해시대3」의 파르테논 신전(발견물 23)",
        Author: "대항해시대3 리메이크",
        License: "원본 게임 자료(예제용)");

    /// <summary>예제 그림 — 앱에 실린 돌묵상어 그림(발견물 그림 84번)이다.</summary>
    public const int ExamplePicture = 84;

    /// <summary>
    /// 예제 — 앱에 실린 돌묵상어(발견물 274)를 이 창의 칸 모양으로 옮긴 것. 빈 창에서 무엇을 적을지 보고 따라 하라고 둔다.
    /// </summary>
    /// <remarks>
    /// 값은 <c>발견물-고친것.json</c> · <c>힌트-고친것.json</c> · <c>소문-고친것.json</c> · <c>발견물설명.json</c> ·
    /// <c>발견이벤트.json</c>(파트 274) 그대로다. 장면의 효과음 두 줄(첨벙 · 발견)은 이 창에서 못 적어 뺐다.
    /// </remarks>
    public static Entry Example { get; } = new(
        ExampleUuid, "돌묵상어", Category: 6, Reward: 30000, OnLand: false, OpenAtStart: true,
        X1: 1168, Y1: 224, X2: 1194, Y2: 240,
        HintName: "햇볕을 쬐는 큰 물고기", HintGrade: 2, HintCategory: 5, HintFunds: 30000, HintDeadline: 4,
        HintText: "북쪽 바다에는 작은 배보다도 큰 물고기가 산다고 한다. 동굴 같은 입을 벌린 채 수면 가까이를 떠다니지만 사람을 해치지는 않는다. 볕이 좋은 날이면 등지느러미를 물 밖으로 내놓고 햇볕을 쬔다고 한다.",
        RumorCities: [], RumorText: "",
        Rumors:
        [
            new([43, 42, 40], "스코틀랜드 서쪽 섬들 앞바다에 배만 한 물고기가 입을 벌린 채 떠다닌다더군. 볕 좋은 날이면 등지느러미가 물 위로 보인다고 하네."),
        ],
        Book: "박물지",
        Description: "북대서양을 비롯한 온대 바다에 사는 거대한 상어. 고래상어 다음으로 큰 물고기로 몸길이가 10미터를 넘기도 한다. 큰 입을 벌린 채 수면 가까이를 헤엄치며 작은 먹이를 걸러 먹는다. 성질이 온순해 사람을 해치지 않는다.",
        Chance: 3,
        Lines:
        [
            new("say", "감찰관", "사， 상어다！ 어서 배를 돌려라！"),
            new("say", "부관", "아니， 덤벼들지 않습니다． 입을 벌린 채 천천히 헤엄치고 있을 뿐입니다．"),
            new("say", null, "첨벙！"),
            new("picture"),
            new("say", "부관", "저 입을 보십시오！ 사람 하나쯤은 통째로 들어가겠습니다．"),
            new("say", "감찰관", "이빨이 보이지 않는군． 바닷물을 들이마시고 있는 것인가？"),
            new("say", "부관", "작은 먹이를 물과 함께 걸러 먹는 모양입니다． 온순한 상어로군요．"),
            new("found", null, "돌묵상어를 발견했다！"),
            new("say", "감찰관", "이렇게 큰 물고기가 햇볕을 쬐며 떠다니다니···． 세상은 넓구나．"),
        ],
        Credit: "글: 위키백과 「돌묵상어」 ko.wikipedia.org/wiki/돌묵상어 (CC BY-SA 4.0)\n그림: Greg Skomal / NOAA Fisheries Service, 위키미디어 공용, 퍼블릭 도메인",
        Author: "대항해시대3 리메이크",
        License: "CC BY-SA 4.0");

    /// <summary>이 PC 에서 받은 번호.</summary>
    public readonly record struct Numbers(int Id, int Serial, int Hint, int Picture, int Movie);

    /// <summary>읽어 둔 한 벌 — 알맹이와 받은 번호.</summary>
    public sealed record Loaded(Entry Entry, Numbers Numbers, string Folder)
    {
        /// <summary>그림 파일(320x240 png). 없으면 null.</summary>
        public string? PicturePath => File.Exists(Path.Combine(Folder, PictureFile)) ? Path.Combine(Folder, PictureFile) : null;

        /// <summary>동영상 파일(<c>movie.mp4</c> 따위, <see cref="MovieFiles.Extensions"/>). 없으면 null.</summary>
        public string? MoviePath => MovieIn(Folder);
    }

    /// <summary>그 폴더의 동영상 파일. 없으면 null.</summary>
    private static string? MovieIn(string folder) =>
        MovieFiles.Extensions.Select(ext => Path.Combine(folder, MovieStem + ext)).FirstOrDefault(File.Exists);

    private const string EntryFile = "discovery.json", PictureFile = "picture.png", MovieStem = "movie";

    /// <summary>내보낸 파일에 함께 담는 책 — 힌트를 실을 책이 사람이 더하거나 고친 책일 때만 있다.</summary>
    private const string BookFile = "book.json";

    /// <summary>모아 둔 자리.</summary>
    public static string Folder =>
        UserDataFolder.Combine("discoveries");

    private static readonly JsonSerializerOptions Pretty = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static List<Loaded>? _all;
    private static Dictionary<int, Loaded>? _byId, _bySerial, _byHint, _byPicture, _byMovie;
    private static readonly Dictionary<int, byte[]> SceneCache = [];

    /// <summary>더하거나 고치거나 지웠을 때 — 표를 들고 있던 쪽이 다시 읽는다.</summary>
    public static event Action? Changed;

    /// <summary>모드 「추가 발견물」을 켰을 때만 낸다.</summary>
    private static bool On => Settings.GameSettings.ExtraDiscoveries;

    /// <summary>지어 둔 것 전부(모드와 상관없이).</summary>
    public static IReadOnlyList<Loaded> All
    {
        get
        {
            if (_all != null) return _all;
            var entries = new List<(Entry, string)>();
            try
            {
                if (Directory.Exists(Folder))
                    foreach (string dir in Directory.GetDirectories(Folder))
                    {
                        string file = Path.Combine(dir, EntryFile);
                        if (!File.Exists(file)) continue;
                        try
                        {
                            if (JsonSerializer.Deserialize<Entry>(File.ReadAllText(file)) is { Uuid.Length: > 0 } e) entries.Add((e, dir));
                        }
                        catch (JsonException) { }
                    }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

            // 번호는 UUID 차례로 받는다 — 셈이 겹칠 때 누가 다음 칸으로 밀릴지가 PC 마다 같게.
            var taken = new[] { new HashSet<int>(), new HashSet<int>(), new HashSet<int>(), new HashSet<int>(), new HashSet<int>() };
            var loaded = new List<Loaded>();
            foreach (var (e, dir) in entries.OrderBy(x => x.Item1.Uuid, StringComparer.Ordinal))
            {
                int Take(int kind)
                {
                    int span = NumberEnd - NumberBase + 1;
                    int n = NumberBase + (int)(BitConverter.ToUInt32(SHA256.HashData(Encoding.UTF8.GetBytes($"{e.Uuid}:{kind}")), 0) % (uint)span);
                    while (!taken[kind].Add(n)) n = n >= NumberEnd ? NumberBase : n + 1;
                    return n;
                }
                loaded.Add(new Loaded(e, new Numbers(Take(0), Take(1), Take(2), Take(3), Take(4)), dir));
            }
            _all = loaded;
            _byId = loaded.ToDictionary(l => l.Numbers.Id);
            _bySerial = loaded.ToDictionary(l => l.Numbers.Serial);
            _byHint = loaded.ToDictionary(l => l.Numbers.Hint);
            _byPicture = loaded.ToDictionary(l => l.Numbers.Picture);
            _byMovie = loaded.ToDictionary(l => l.Numbers.Movie);
            return _all;
        }
    }

    /// <summary>사람이 지은 아이템이 바뀌었을 때 — 발견물 줄 · 구운 장면이 그 번호를 들고 있다.</summary>
    internal static void ItemsChanged() => Forget();

    private static void Forget()
    {
        _all = null;
        _byId = _bySerial = _byHint = _byPicture = _byMovie = null;
        lock (SceneCache) SceneCache.Clear();
        Changed?.Invoke();
    }

    private static Loaded? ById(int id) { _ = All; return On && _byId!.TryGetValue(id, out var l) ? l : null; }

    // ── 표에 얹는 것 ──────────────────────────────────────────────

    /// <summary>발견물 표 줄들(모드를 켰을 때).</summary>
    public static IEnumerable<DiscoveryTable.Record> Records => On ? All.Select(ToRecord) : [];

    /// <summary>발견물 표에 얹히는 줄 수(모드를 껐으면 0).</summary>
    public static int Count => On ? All.Count : 0;

    /// <summary>그 번호로 지은 발견물이 있는지(모드를 켰을 때).</summary>
    public static bool Has(int id) => ById(id) != null;

    /// <summary>그 번호의 발견물 줄. 없으면 null.</summary>
    public static DiscoveryTable.Record? Record(int id) => ById(id) is { } l ? ToRecord(l) : null;

    private static DiscoveryTable.Record ToRecord(Loaded l)
    {
        var e = l.Entry;
        return new DiscoveryTable.Record(l.Numbers.Id, e.Name, e.Category, l.Numbers.Serial, e.Reward, GivenItem(e),
            Indirect: false, e.OpenAtStart, e.OnLand, Once: false,
            Math.Min(e.X1, e.X2), Math.Min(e.Y1, e.Y2), Math.Max(e.X1, e.X2), Math.Max(e.Y1, e.Y2),
            Picture: l.PicturePath != null ? l.Numbers.Picture : -1, Movie: l.MoviePath != null ? l.Numbers.Movie : -1,
            Erase: [65535, 65535, 65535, 65535], SoldIn: -1, Clip: -1);
    }

    /// <summary>힌트들(모드를 켰을 때).</summary>
    public static IEnumerable<HintTable.Hint> Hints => On ? All.Where(l => l.Entry.HasHint).Select(ToHint) : [];

    /// <summary>그 번호의 힌트. 없으면 null.</summary>
    public static HintTable.Hint? Hint(int id)
    {
        _ = All;
        return On && _byHint!.TryGetValue(id, out var l) && l.Entry.HasHint ? ToHint(l) : null;
    }

    private static HintTable.Hint ToHint(Loaded l)
    {
        var e = l.Entry;
        return new HintTable.Hint(l.Numbers.Hint, e.HintName, Math.Clamp(e.HintGrade, 1, 3), e.HintCategory,
                                  Math.Max(0, e.HintFunds), Math.Max(1, e.HintDeadline), l.Numbers.Serial, e.HintText);
    }

    /// <summary>
    /// 술집 소문들(모드를 켰을 때) — 발견물마다 적어 둔 벌을 다 낸다. 소문 글이 빈 벌은 안 낸다. 원본 표처럼 같은 발견물 줄이
    /// 여럿이면 술집이 이 도시가 든 줄을 먼저 고르므로(<c>0x0042E780</c>) 도시마다 다른 글이 나온다.
    /// </summary>
    public static IEnumerable<RumorTable.Rumor> Rumors => On ? All.Where(l => l.Entry.HasHint).SelectMany(RumorsFor) : [];

    /// <summary>한 발견물의 소문 줄들 — 열쇠는 <see cref="RumorId"/>.</summary>
    internal static IEnumerable<RumorTable.Rumor> RumorsFor(Loaded l) =>
        RumorsOf(l.Entry).Select((r, i) => (r, i)).Where(x => x.r.Text.Length > 0)
            .Select(x => RumorTable.UserRumor(RumorId(l.Entry.Uuid, x.i), l.Numbers.Serial, Cities(x.r.Cities), x.r.Text));

    /// <summary>소문 도시 넷 칸 — 원본 줄처럼 남는 칸은 -1.</summary>
    private static int[] Cities(int[]? cities)
    {
        var four = new[] { -1, -1, -1, -1 };
        for (int i = 0; i < Math.Min(4, cities?.Length ?? 0); i++) four[i] = cities![i];
        return four;
    }

    /// <summary>
    /// 그 책에 실을 힌트 번호들(모드를 켰을 때). 책 고유 번호(<paramref name="bookUuid"/>, 더한 책)를 가리킨 발견물은 그 번호로만,
    /// 고유 번호가 없는 발견물(원본 책 · 예전에 지은 것)은 제목으로 맞댄다.
    /// </summary>
    public static IEnumerable<int> HintsInBook(string title, string? bookUuid = null) =>
        On ? All.Where(l => l.Entry.HasHint && Points(l.Entry, title, bookUuid)).Select(l => l.Numbers.Hint) : [];

    private static bool Points(Entry e, string title, string? bookUuid) =>
        e.BookId is { Length: > 0 } id ? id == bookUuid : e.Book.Length > 0 && e.Book == title;

    /// <summary>그 번호의 설명 글. 없으면 null.</summary>
    public static string? Description(int id) => ById(id)?.Entry.Description;

    /// <summary>그 그림 번호의 그림 파일. 없으면 null.</summary>
    public static string? PicturePath(int picture)
    {
        _ = All;
        return On && _byPicture!.TryGetValue(picture, out var l) ? l.PicturePath : null;
    }

    /// <summary>그 동영상 번호의 동영상 파일. 없으면 null.</summary>
    public static string? MoviePath(int movie)
    {
        _ = All;
        return On && _byMovie!.TryGetValue(movie, out var l) ? l.MoviePath : null;
    }

    /// <summary>그 번호의 발견 대본 파트(구운 바이트). 없으면 null.</summary>
    public static byte[]? ScenePart(int id)
    {
        if (ById(id) is not { } l) return null;
        lock (SceneCache)
        {
            if (!SceneCache.TryGetValue(id, out var bytes))
                SceneCache[id] = bytes = Compile(l, out _) ?? [];
            return bytes.Length > 0 ? (byte[])bytes.Clone() : null;
        }
    }

    // ── 장면 ──────────────────────────────────────────────────

    /// <summary>
    /// 장면 줄을 발견 대본 파트로 굽는다 — 여우원숭이(275)와 같은 꼴이다: 확률 조건 덩이 하나, 몸통 덩이 하나.
    /// </summary>
    public static byte[]? Compile(Loaded l, out string error)
    {
        var e = l.Entry;
        JsonObject Say(string text, string? speaker)
        {
            var args = new JsonObject();
            if (!string.IsNullOrWhiteSpace(speaker)) args["Speaker"] = speaker.Trim();
            args["Text"] = text;
            return new JsonObject { ["OpCode"] = "00 0A", ["Call"] = "Say", ["Args"] = args };
        }
        JsonObject End() => new() { ["OpCode"] = "FF", ["Call"] = "End" };

        var body = new JsonArray();
        void Found()
        {
            body.Add(new JsonObject { ["OpCode"] = "0E 03", ["Call"] = "PlaySound", ["Args"] = new JsonObject { ["Id"] = 75 } });
            body.Add(Say($"{e.Name}{Josa(e.Name)} 발견했다！", null));
            body.Add(new JsonObject { ["OpCode"] = "01 0B", ["Call"] = "Discover", ["Args"] = new JsonObject { ["Discovery"] = l.Numbers.Id } });
        }
        void Emit(IEnumerable<SceneLine> lines)
        {
        foreach (var line in lines)
            switch (line.Kind)
            {
                case "movie" when l.MoviePath != null:
                    body.Add(new JsonObject { ["OpCode"] = "00 02", ["Call"] = "PlayVideo", ["Args"] = new JsonObject { ["Id"] = l.Numbers.Movie } });
                    break;
                case "picture" when l.PicturePath != null:
                    body.Add(new JsonObject { ["OpCode"] = "00 01", ["Call"] = "ShowDStill", ["Args"] = new JsonObject { ["Id"] = l.Numbers.Picture } });
                    break;
                case "found" when line.Text.Length == 0:
                    Found();
                    break;
                case "found":
                    body.Add(new JsonObject { ["OpCode"] = "0E 03", ["Call"] = "PlaySound", ["Args"] = new JsonObject { ["Id"] = 75 } });
                    body.Add(Say(line.Text, null));
                    body.Add(new JsonObject { ["OpCode"] = "01 0B", ["Call"] = "Discover", ["Args"] = new JsonObject { ["Discovery"] = l.Numbers.Id } });
                    break;
                case "say" when line.Text.Length > 0:
                    body.Add(SayLine(line.Text, line.Speaker, line.Face));
                    break;
                // 아이템은 번호(앱에 실린 것)나 UUID(사람이 지은 것)로 든다 — UUID 는 이 PC 에서 받은 번호로 바꾼다. 없는 아이템이면 건너뛴다.
                case "item" when UserItems.Resolve(line.Text) is int item:
                    body.Add(new JsonObject { ["OpCode"] = "00 05", ["Call"] = "GiveItem", ["Args"] = new JsonObject { ["Item"] = item } });
                    break;
                case "gameover":
                    body.Add(new JsonObject { ["OpCode"] = "4A", ["Call"] = "GameOver" });
                    break;
                // 효과음은 파트 번호로 들고 사운드 ID(파트 + 28)로 낸다 — 원본 대본의 「0E 03」과 같다. 어긋난 번호면 건너뛴다.
                case "sound" when SoundPart(line.Text) is int part:
                    body.Add(new JsonObject { ["OpCode"] = "0E 03", ["Call"] = "PlaySound", ["Args"] = new JsonObject { ["Id"] = part + WaveBank.FirstSoundId } });
                    break;
                // 날짜 경과 — 미케네 · 페르세폴리스의 발굴처럼 며칠이 지난다(「32」). 범위면 그 사이에서 굴린다.
                case "days" when DaysRange(line.Text) is var (from, to):
                    body.Add(new JsonObject
                    {
                        ["OpCode"] = "32", ["Call"] = "AdvanceDays",
                        ["Args"] = new JsonObject
                        {
                            ["Days"] = to > from
                                ? new JsonObject { ["Random"] = new JsonObject { ["From"] = from, ["Width"] = to - from + 1 } }
                                : new JsonObject { ["Const"] = from },
                        },
                    });
                    break;
            }
        }

        /// <summary>
        /// 싸움 한 줄 — 해전이면 적 함대와 0D 0D(SeaTerms), 육상전이면 그림 벌 · 병력을 맞춘 뒤 2F 0D 인물, 미니게임이면 0E 04
        /// (코인 게임 · 발라몬의 탑은 원본처럼 0E 14), 일기토면 0C 0D(DuelTerms)다. 모두 이겼는지를 「마지막 결과」에 둔다.
        /// </summary>
        void Fight(SceneLine line)
        {
            if (line.Kind == "minigame")
            {
                var (game, planks) = MinigameOf(line.Text) ?? (DisevMinigame.Fishing, 0);
                body.Add(DisevMinigameExtensions.ByPuzzleCommand(game)
                    ? new JsonObject { ["OpCode"] = "0E 14", ["Call"] = "PuzzleMinigame", ["Args"] = new JsonObject { ["Discs"] = planks, ["Game"] = (int)game } }
                    : new JsonObject { ["OpCode"] = "0E 04", ["Call"] = "Minigame", ["Args"] = new JsonObject { ["Game"] = (int)game } });
                return;
            }
            if (line.Kind == "duel")
            {
                foreach (var op in DuelTerms.Bake(line.Text)) body.Add(op);
                return;
            }
            if (line.Kind == "battle")
            {
                foreach (var op in SeaTerms.Bake(line.Text, e.Fleets)) body.Add(op);
                return;
            }
            var t = LandTerms(line.Text);
            if (t.DuelSet >= 0)
                body.Add(new JsonObject { ["OpCode"] = "26 0F", ["Call"] = "SetDuelSet", ["Args"] = new JsonObject { ["Set"] = t.DuelSet } });
            if (t.Ours >= 0)
                body.Add(new JsonObject
                {
                    ["OpCode"] = "26 1C", ["Call"] = "SetStat",
                    ["Args"] = new JsonObject { ["Stat"] = 2, ["Value"] = new JsonObject { ["Const"] = t.Ours } },
                });
            if (t.FoeFrom >= 0)
                body.Add(new JsonObject
                {
                    ["OpCode"] = "26 1C", ["Call"] = "SetStat",
                    ["Args"] = new JsonObject
                    {
                        ["Stat"] = 16,
                        ["Value"] = t.FoeTo > t.FoeFrom
                            ? new JsonObject { ["Random"] = new JsonObject { ["From"] = t.FoeFrom, ["Width"] = t.FoeTo - t.FoeFrom + 1 } }
                            : new JsonObject { ["Const"] = t.FoeFrom },
                    },
                });
            body.Add(new JsonObject { ["OpCode"] = "2F 0D", ["Call"] = "LandBattle", ["Args"] = new JsonObject { ["Person"] = Math.Max(0, t.Person) } });
        }

        var all = e.Lines ?? [];
        int battle = all.FindIndex(IsContest);
        if (battle < 0)
        {
            Emit(all);
            // 「found」 줄이 없으면 끝에 붙인다 — 발견이 안 적히면 영영 안 찾은 것으로 남는다.
            if (!all.Any(x => x.Kind == "found")) Found();
            body.Add(new JsonObject { ["OpCode"] = "4C", ["Call"] = "EndDone" });
            body.Add(End());
        }
        else
        {
            // 원본 크라켄(파트 197)과 같은 꼴 — 싸움 뒤 지면(결과 거짓) 놓친 갈래로 뛰고, 이기면 발견하고 「성공」을 둔 뒤
            // 43 47 이 놓친 갈래를 건너뛴다. 놓치면 「실패」라 다음에 그 자리에 가면 또 덤빈다(놓친 갈래에 「게임 오버」를 두면 끝난다).
            int lose = all.FindIndex(battle + 1, x => x.Kind == "lose");
            var win = lose < 0 ? all.Skip(battle + 1).ToList() : all.Skip(battle + 1).Take(lose - battle - 1).ToList();
            var missed = lose < 0 ? [] : all.Skip(lose + 1).ToList();

            Emit(all.Take(battle));
            Fight(all[battle]);
            body.Add(new JsonObject { ["OpCode"] = "43 45", ["GotoIf"] = new JsonObject { ["Call"] = "ResultFalse" }, ["Target"] = "LOSE" });
            Emit(win);
            // 발견 줄이 싸움 앞에 있으면(원본 파르테논처럼 먼저 알리고 싸운다) 다시 붙이지 않는다.
            if (!all.Any(x => x.Kind == "found")) Found();
            body.Add(new JsonObject { ["OpCode"] = "4C", ["Call"] = "EndDone" });
            body.Add(new JsonObject { ["Label"] = "LOSE", ["OpCode"] = "43 47", ["GotoIf"] = new JsonObject { ["Call"] = "Result" }, ["Target"] = "END" });
            Emit(missed);
            // 미니게임에 지면 원본 존왕의 술잔(낚시)처럼 결과 2(4E)로 끝낸다 — 4D 는 매듭을 지어(DiscoveryLog.Settle) 다시 못 한다.
            // 일기토와 함대 해전도 같다 — 안 그러면 한 번 지고 나서 영영 못 찾는다. 바다 괴물은 모드 「괴물 다시 만나기」가 맡는다.
            body.Add(all[battle].Kind is "minigame" or "duel" || SeaTerms.AnyFleet([all[battle]])
                ? new JsonObject { ["OpCode"] = "4E", ["Call"] = "EndUnhandled" }
                : new JsonObject { ["OpCode"] = "4D", ["Call"] = "EndFailed" });
            body.Add(new JsonObject { ["Label"] = "END", ["OpCode"] = "FF", ["Call"] = "End" });
        }

        var cond = new JsonArray
        {
            new JsonObject
            {
                ["OpCode"] = "2E 1A", ["Call"] = "RandomChance",
                ["Args"] = new JsonObject { ["Denominator"] = Math.Max(1, e.Chance), ["Success"] = 1 },
            },
            End(),
        };
        var part = new JsonObject
        {
            ["Index"] = l.Numbers.Id,
            ["Step"] = l.Numbers.Id,
            ["Slots"] = new JsonArray { new JsonObject { ["Condition"] = 0, ["Body"] = 1 } },
            ["Chunks"] = new JsonArray { cond, body },
        };
        try
        {
            if (part.Deserialize<DisevBook.Entry>() is not { } entry) { error = "장면을 못 읽었습니다"; return null; }
            return DisevBook.Compile(entry, out error);
        }
        catch (JsonException ex) { error = ex.Message; return null; }
    }

    /// <summary>받침이 있으면 「을」, 없으면 「를」.</summary>
    private static string Josa(string name) =>
        name.Length > 0 && name[^1] is >= '가' and <= '힣' && (name[^1] - '가') % 28 != 0 ? "을" : "를";

    // ── 짓기 · 고치기 · 지우기 ─────────────────────────────────

    /// <summary>빈 발견물 하나 — 새 UUID 를 받는다.</summary>
    public static Entry Blank(string author = "") => new(
        Guid.NewGuid().ToString(), "새 발견물", Category: 6, Reward: 30000, OnLand: true, OpenAtStart: true,
        X1: -1, Y1: -1, X2: -1, Y2: -1,
        HintName: "새 힌트", HintGrade: 2, HintCategory: 5, HintFunds: 30000, HintDeadline: 4, HintText: "",
        RumorCities: [], RumorText: "", Rumors: [], Book: "박물지", Description: "",
        Chance: 3,
        Lines:
        [
            new("say", "부관", "제독！ 저기를 보십시오．"),
            new("picture"),
            new("found"),
        ],
        Author: author);

    /// <summary>적는다 — 그림을 주면 그림도 갈아 넣는다(320x240 BGRA).</summary>
    /// <param name="movie">동영상 파일을 갈아 넣을 때 그 자리. 빈 글이면 동영상을 뺀다. null 이면 그대로 둔다.</param>
    public static string? Save(Entry entry, (uint[] Bgra, int Width, int Height)? picture = null, string? movie = null)
    {
        try
        {
            string dir = Path.Combine(Folder, entry.Uuid);
            Directory.CreateDirectory(dir);
            entry = entry with { Fleets = SeaTerms.Embed(entry.Lines ?? [], entry.Fleets) };
            File.WriteAllText(Path.Combine(dir, EntryFile), JsonSerializer.Serialize(Normalized(entry) with { Version = VersionOf(entry) }, Pretty));
            if (picture is var (bgra, w, h)) SavePng(bgra, w, h, Path.Combine(dir, PictureFile));
            if (movie is { Length: > 0 })
            {
                string ext = Path.GetExtension(movie).ToLowerInvariant();
                if (!MovieFiles.Extensions.Contains(ext)) return $"{ext} 는 넣을 수 없는 동영상입니다 — {string.Join(" ", MovieFiles.Extensions)}";
                string target = Path.Combine(dir, MovieStem + ext);
                // 붙들어 둔 뒤 옛 것을 지운다 — 다른 확장자의 옛 동영상이 남지 않게.
                File.Copy(movie, target + ".part", overwrite: true);
                DeleteMovies(dir);
                File.Move(target + ".part", target);
            }
            else if (movie is { Length: 0 }) DeleteMovies(dir);
            Forget();
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ex.Message; }
    }

    /// <summary>지운다.</summary>
    public static void Delete(string uuid)
    {
        try { Directory.Delete(Path.Combine(Folder, uuid), recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        Forget();
    }

    private static void DeleteMovies(string dir)
    {
        foreach (string ext in MovieFiles.Extensions)
            if (File.Exists(Path.Combine(dir, MovieStem + ext))) File.Delete(Path.Combine(dir, MovieStem + ext));
    }

    private static void SavePng(uint[] bgra, int width, int height, string path)
    {
        var art = BitmapSource.Create(width, height, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, bgra, width * 4);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(art));
        using var file = File.Create(path);
        png.Save(file);
    }

    // ── 내보내기 · 불러오기 ─────────────────────────────────────

    /// <summary>
    /// 한 벌을 <c>.cdsdiscovery</c>(zip) 하나로 내보낸다 — 장면이 주는 사람이 지은 아이템(<c>items/{UUID}/</c>)도 함께 담는다.
    /// 잘 됐으면 null, 아니면 까닭.
    /// </summary>
    public static string? Export(string uuid, string path)
    {
        if (All.FirstOrDefault(l => l.Entry.Uuid == uuid) is not { } l) return "그 발견물이 없습니다";
        try
        {
            if (File.Exists(path)) File.Delete(path);
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            zip.CreateEntryFromFile(Path.Combine(l.Folder, EntryFile), EntryFile);
            if (l.PicturePath is { } picture) zip.CreateEntryFromFile(picture, PictureFile);
            if (l.MoviePath is { } movie) zip.CreateEntryFromFile(movie, Path.GetFileName(movie), CompressionLevel.NoCompression);
            foreach (string item in ItemRefs(l.Entry)) UserItems.WriteTo(zip, item);
            // 힌트를 실을 책이 이 PC 에서 더하거나 고친 책이면 그 책도 담는다 — 제목만 적어 두면 불러온 PC 에 그 책이 없어
            // 힌트가 어느 서가에도 안 꽂힌다.
            if (l.Entry.HasHint
                && (l.Entry.BookId.Length > 0
                        ? BookEdits.ByUuid(l.Entry.BookId)
                        : l.Entry.Book.Length > 0
                            ? BookEdits.All.Values.Where(b => b.Title == l.Entry.Book || StandardText.Apply(b.Title) == l.Entry.Book)
                                                  .Select(b => (BookTable.Book?)b).FirstOrDefault()
                            : null) is { } book)
            {
                var head = zip.CreateEntry(BookFile);
                using var writer = new StreamWriter(head.Open());
                // 고유 번호째 담는다 — 불러온 PC 에서도 같은 번호로 이어진다.
                writer.Write(JsonSerializer.Serialize(l.Entry.BookId.Length > 0 ? book : book with { Title = l.Entry.Book }, Pretty));
            }
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { return ex.Message; }
    }

    /// <summary>
    /// 불러온다 — 같은 UUID 가 있으면 <paramref name="overwrite"/> 로 물어 덮는다. 불러온 것(못 했으면 null)과 알릴 말.
    /// 파일에 든 아이템도 들인다(<see cref="UserItems.ImportFrom"/>) — 같은 UUID 의 아이템이 있으면 번호를 그대로 두고, 알맹이가 다를 때만
    /// <paramref name="overwriteItem"/> 으로 물어 덮는다. 새 아이템은 이 PC 의 빈 번호를 받으니 남의 PC 번호와 겹칠 일이 없다.
    /// </summary>
    public static (Entry? Entry, string Message) Import(string path, Func<Entry, Entry, bool> overwrite,
                                                        Func<UserItems.Entry, UserItems.Entry, bool>? overwriteItem = null,
                                                        BookTable? books = null)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            if (zip.GetEntry(EntryFile) is not { } head) return (null, "발견물 파일이 아닙니다(discovery.json 이 없습니다).");
            Entry? entry;
            using (var stream = head.Open()) entry = JsonSerializer.Deserialize<Entry>(stream);
            if (entry is not { Uuid.Length: > 0 } || !Guid.TryParse(entry.Uuid, out _)) return (null, "discovery.json 을 읽지 못했습니다.");
            if (entry.Version > FormatVersion) return (null, "더 새 버전의 게임에서 만든 발견물입니다. 게임을 업데이트해 주세요.");

            if (All.FirstOrDefault(l => l.Entry.Uuid == entry.Uuid) is { } had && !overwrite(had.Entry, entry))
                return (null, "불러오지 않았습니다.");

            // 아이템을 먼저 들인다 — 발견물 줄(발견하면 주는 아이템)이 아이템 번호를 찾아 쥔다.
            var items = UserItems.ImportFrom(zip, overwriteItem);

            // 파일에 책이 담겨 있고 이 PC 에 그 제목의 책이 없으면 더한다 — 있으면(원본 책이거나 먼저 불러온 것) 그대로 둔다.
            // 책 고유 번호(BookId)가 있으면 그 번호의 책이 이 PC 에 있는지로, 없으면(예전 파일) 제목으로 본다.
            string? addedBook = null;
            bool linked = false;
            bool haveBook = entry.BookId.Length > 0 ? BookEdits.ByUuid(entry.BookId) != null : books?.HasTitle(entry.Book) == true;
            if (entry.HasHint && (entry.BookId.Length > 0 || entry.Book.Length > 0) && books != null && !haveBook
                && zip.GetEntry(BookFile) is { } bookHead)
            {
                BookTable.Book shared;
                using (var stream = bookHead.Open()) shared = JsonSerializer.Deserialize<BookTable.Book>(stream);
                // 번호는 이 PC 의 빈 칸으로, 힌트는 원본 것만 남긴다 — 만든 PC 의 커스텀 힌트 번호는 여기서 딴 것이다.
                // 고유 번호는 파일 것을 그대로(예전 파일이라 없으면 새로 받아 발견물이 그 번호를 가리키게 한다).
                string uuid = entry.BookId.Length > 0 ? entry.BookId
                            : !string.IsNullOrEmpty(shared.Uuid) ? shared.Uuid : Guid.NewGuid().ToString();
                string title = entry.BookId.Length > 0 && !string.IsNullOrEmpty(shared.Title) ? shared.Title : entry.Book;
                BookEdits.Set(shared with
                {
                    Index = books.NextIndex(), Title = title, Author = shared.Author ?? "",
                    Cities = shared.Cities ?? [], Hints = [.. (shared.Hints ?? []).Where(books.IsOriginalHint)], Uuid = uuid,
                });
                addedBook = title;
                if (entry.BookId != uuid) { entry = entry with { BookId = uuid }; linked = true; }
            }

            string dir = Path.Combine(Folder, entry.Uuid);
            Directory.CreateDirectory(dir);
            if (linked) File.WriteAllText(Path.Combine(dir, EntryFile), JsonSerializer.Serialize(entry, Pretty));
            else head.ExtractToFile(Path.Combine(dir, EntryFile), overwrite: true);
            string picture = Path.Combine(dir, PictureFile);
            if (zip.GetEntry(PictureFile) is { } art) art.ExtractToFile(picture, overwrite: true);
            else if (File.Exists(picture)) File.Delete(picture);
            DeleteMovies(dir);
            if (zip.Entries.FirstOrDefault(z => Path.GetFileNameWithoutExtension(z.Name) == MovieStem
                                               && MovieFiles.Extensions.Contains(Path.GetExtension(z.Name).ToLowerInvariant())) is { } clip)
                clip.ExtractToFile(Path.Combine(dir, MovieStem + Path.GetExtension(clip.Name).ToLowerInvariant()), overwrite: true);
            Forget();
            var numbers = All.First(l => l.Entry.Uuid == entry.Uuid).Numbers;
            // 알릴 말은 줄로 잇는다 — 번역(Lang)이 줄마다 틀을 맞춘다.
            var message = new List<string> { $"「{entry.Name}」 을 불러왔습니다 — 발견물 {numbers.Id}번." };
            var got = items.Added.Concat(items.Replaced).ToList();
            if (got.Count > 0) message.Add($"아이템도 불러왔습니다 — {string.Join(" · ", got.Select(i => $"{i.Entry.Name}({i.Id}번)"))}.");
            if (addedBook != null) message.Add($"힌트를 실을 책 「{addedBook}」 도 더했습니다.");
            if (items.Kept.Count > 0) message.Add($"이미 있던 아이템 {items.Kept.Count}개는 그대로 두었습니다.");
            int missing = ItemRefs(entry).Count(u => UserItems.ByUuid(u) == null);
            if (missing > 0) message.Add($"장면이 주는 아이템 {missing}개가 파일에 없어 그 줄은 건너뜁니다.");
            return (entry, string.Join("\n", message));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                                      or JsonException or NotSupportedException)
        {
            return (null, $"불러오지 못했습니다 — {ex.Message}");
        }
    }
}
