using System.Buffers.Binary;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using CdsHelper.Game.Local.Helpers;
using CdsHelper.Support.Local.Helpers;

namespace CdsHelper.Game.Engine.Disev;

/// <summary>
/// 발견 이벤트 대본을 통째로 적어 둔 것 — <c>발견이벤트.json</c>.
/// </summary>
/// <remarks>
/// <b>차례가 이렇다.</b>
/// <list type="number">
///   <item>표 자리(<c>exe-tables\disev.json</c>, 설치판은 <c>%LOCALAPPDATA%\CdsHelper\current\exe-tables</c>)에 적어 둔 것이 있으면 <b>그것을 읽는다</b>.
///         업데이트가 그 폴더를 갈아 끼우므로 사람이 고친 책은 <c>disev-kept</c> 에 한 벌 지켜 둔다(<see cref="CheckKept"/>). 대본은 아직 커스텀 팩에 안 담긴다.</item>
///   <item>없으면 <b>앱 옆에 실어 둔 <c>발견이벤트.json</c></b>(<see cref="BundledPath"/>)을 먼저 적어 두고 그것을 읽는다.</item>
///   <item>편집기가 고치는 것도 적어 둔 JSON 이다.</item>
/// </list>
/// <b><c>DISEV.CDS</c> 는 안 읽는다.</b> 실어 둔 JSON 은 원본 <c>DISEV.CDS</c> 를 한 번 떠서 저장소
/// (<c>CdsHelper/발견이벤트.json</c>)에 넣은 것이라, 게임 폴더에 그 파일이 없어도 대본이 돈다.
///
/// 파트 하나를 <b>덩이마다 줄 나무 하나</b>로 적는다(<see cref="Entry"/> · <see cref="DisevTree"/>). 슬롯 표는
/// 오프셋 대신 덩이 번호로 적고, 머리말은 적을 때 다시 셈한다 — 그래야 덩이 하나를
/// 손으로 늘리고 줄여도 파일이 깨지지 않는다.
///
/// <b>앱이 새로 실려도 적어 둔 것은 저절로 안 바뀐다.</b> 사람이 고쳐 둔 대본을 말없이
/// 지울 수는 없다. 실린 원본으로 되돌리려면 편집기의 「원본에서 다시 뜨기」를 누른다.
/// </remarks>
public sealed class DisevBook
{
    /// <summary>적어 둘 파일 이름(<c>발견이벤트.json</c>).</summary>
    public const string CacheName = "발견이벤트";

    /// <summary>
    /// 이 집이 다룰 수 있는 <b>대본 책</b> 열하나 — 발견 이벤트, 미리 만든 주인공 둘의 이야기, 새 주인공의
    /// 국적 x 직업 개인 이야기 여덟이다.
    /// </summary>
    /// <remarks>
    /// <c>STORY0.CDS</c> · <c>STORY1.CDS</c> 는 <b>그릇도 말도 DISEV.CDS 와 같다</b> — 같은
    /// Ls12 아카이브에 같은 명령을 쓴다(파트 열일곱). 다른 것은 파트 번호가 발견물 번호가
    /// 아니라 <b>마당 안의 장면 번호</b>라는 것뿐이라, 읽고 고치는 길은 그대로 쓴다.
    /// </remarks>
    public static (string Cache, string Title, string Source)[] Books =>
        [.. BuiltIn, .. Scenarios.All.Select(s => (s.Book, $"시나리오({s.Title})", ""))];

    /// <summary>앱에 박아 둔 책 — 뒤에 손으로 지은 시나리오의 책(<see cref="Scenarios"/>)이 붙어 <see cref="Books"/> 가 된다.</summary>
    private static readonly (string Cache, string Title, string Source)[] BuiltIn =
    [
        (CacheName, "발견 이벤트", "DISEV.CDS"),
        ("이야기0", "이야기 0(라몬)", "STORY0.CDS"),
        ("이야기1", "이야기 1(에밀리오)", "STORY1.CDS"),
        // 새 주인공(NORMAL)의 개인 이야기 — 차례가 곧 국적 x 4 + 직업이다(0x00552750).
        ("PEX", "개인 이야기(포르투갈 탐험가)", "PEX.CDS"),
        ("PDG", "개인 이야기(포르투갈 발굴자)", "PDG.CDS"),
        ("PHT", "개인 이야기(포르투갈 사냥꾼)", "PHT.CDS"),
        ("PCQ", "개인 이야기(포르투갈 정복자)", "PCQ.CDS"),
        ("EEX", "개인 이야기(에스파니아 탐험가)", "EEX.CDS"),
        ("EDG", "개인 이야기(에스파니아 발굴자)", "EDG.CDS"),
        ("EHT", "개인 이야기(에스파니아 사냥꾼)", "EHT.CDS"),
        ("ECQ", "개인 이야기(에스파니아 정복자)", "ECQ.CDS"),
        // 원본에 없는 전역 대본 — 모드 「작위」(Town.Nobility). CDS 가 없어 JSON(exe-tables/작위.json)만 있다.
        ("작위", "전역 이야기(작위)", ""),
        // 원본에 없는 전역 대본 — 마을 사람 대사(교역소 투자 물음 따위). 단계를 안 올려 파트 0 이 늘 걸린다.
        ("마을대사", "전역 이야기(마을 대사)", ""),
        // 원본에 없는 전역 대본 — 1507년 제노바가 프랑스에 넘어간 뒤 제노바 여관의 옛 총독이 저항 자금을 청한다(Discovery.StoryLog.GenoaBook).
        ("제노바저항", "전역 이야기(제노바 저항)", ""),
        // 원본에 없는 전역 대본 — 1500년부터 한양 · 교토 술집의 더한 인물이 도움을 청하고, 들어주면 고용할 수 있게 된다.
        ("황형부탁", "전역 이야기(황형의 부탁)", ""),
        ("미요시부탁", "전역 이야기(미요시 유키나가의 부탁)", ""),
    ];

    /// <summary>
    /// 새 주인공(NORMAL)의 개인 이야기 책 — <c>0x0045ECA8</c> 이 마무리 뒤에 <c>0x00552750[국적 x 4 + 직업]</c> 을
    /// 이야기 관리자(<c>0x004AB420</c>)에 건다. 표 밖이면 null.
    /// </summary>
    public static string? PersonalStory(int nation, int job) =>
        nation is 0 or 1 && job is >= 0 and < 4 ? BuiltIn[3 + nation * 4 + job].Cache : null;

    /// <summary>
    /// 알맹이 모양 판. 1 은 파트 통째 <c>Hex</c>, 2 는 덩이별 16진 글, 3 은 덩이마다 분기로 가른
    /// 줄 나무(<see cref="DisevTree"/>), 4 는 그 줄을 명령 하나씩 떼고 음원·EVSTILL·대사를 칸으로 푼 것,
    /// 5 는 발견 처리(<c>Discover</c>)·아이템 획득(<c>GetItem</c>)·AVI(<c>Avi</c>)·특수 조우(<c>Encounter</c>)·능력치 더하기/빼기(<c>Stat</c>)까지 칸으로 풀고 <c>33</c> 을 제 명령으로 뗀 것이다.
    /// 6 은 cds_disev_editor v1.0 대조로 명령 길이를 바로잡아 다시 가르고, 줄마다 분류(<c>Category</c>)를 붙인 것이다.
    /// 7 은 칸으로 못 푼 명령을 16진 글 대신 <c>{ Category, OpCode, Note }</c> 로 적은 것이다.
    /// 8 은 나무를 버리고 원본 차례 그대로 <b>평평한 줄 배열 + 라벨</b>(<c>Label</c>·<c>Goto</c>)로 적은 것이다.
    /// 9 는 분류(<c>Category</c>)를 빼고 <c>00</c> 무리 명령 이름(<c>Command</c>)을 붙인 것이다.
    /// 10 은 줄을 <b>함수 호출</b>로 적은 것이다 — <c>Call</c>·<c>Args</c>, 분기는 <c>GotoIf</c>·<c>GotoUnless</c>·<c>Target</c>(<see cref="DisevCalls"/>).
    /// 11 은 조건 41 08 · 41 10 · 42 10 · 65 · 59 와 06 한 바이트를, 12 는 40 0D(부관 앉힘)를, 13 은 04 한 바이트(이야기 끝)를, 14 는 38 12(후원자 소개)를, 15 는 슬롯 조건 02 0B · 3A 0B(발견됨·발견 안 됨)를 읽게 되어 다시 적는다.
    /// 옛 판도 읽어서 새 판으로 옮겨 적는다.
    /// </summary>
    private const int SnapshotVersion = 15;

    /// <summary>대본 한 파트.</summary>
    /// <param name="Index">발견물 번호이자 파트 번호(0~273).</param>
    /// <param name="Step">내부 단계 번호(<see cref="DisevPart.Step"/>).</param>
    /// <param name="Slots">슬롯 표 — 오프셋이 아니라 <paramref name="Chunks"/> 의 번호다.</param>
    /// <param name="Chunks">덩이마다 줄 나무 하나(<see cref="DisevTree"/>). 파트 안의 차례 그대로다.</param>
    /// <param name="Hex">
    /// 덩이로 못 나눈 파트의 통째 날바이트. 판 1 파일도 이 칸으로 읽힌다.
    /// 이것이 있으면 나머지 칸은 안 본다.
    /// </param>
    public sealed record Entry(
        int Index,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Step = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<SlotEntry>? Slots = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull), JsonConverter(typeof(DisevChunksConverter))]
        List<List<DisevLine>>? Chunks = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Hex = null);

    /// <summary>슬롯 한 줄 — 조건 덩이와 본문 덩이의 번호.</summary>
    public readonly record struct SlotEntry(int Condition, int Body);

    /// <summary>JSON 으로 적어 두는 알맹이.</summary>
    internal sealed record Snapshot(List<Entry> Parts);

    private readonly List<byte[]> _parts;
    private readonly List<bool> _edited;
    private readonly string _stamp;

    /// <summary>이 책이 적히는 이름(<see cref="Books"/> 의 첫 칸).</summary>
    private readonly string _cache;

    /// <summary>이 책이 적히는 이름. 편집기가 자리를 적을 때 쓴다.</summary>
    public string Cache => _cache;

    private DisevBook(List<byte[]> parts, string stamp, string cache)
    {
        _parts = parts;
        _edited = [.. new bool[parts.Count]];
        _stamp = stamp;
        _cache = cache;
    }

    /// <summary>왜 못 열었는지. 잘 열렸으면 빈 문자열.</summary>
    public static string LastError { get; private set; } = "";

    /// <summary>적어 둔 파일 자리.</summary>
    public static string Path_ => PathOf(CacheName);

    /// <summary>그 책이 적히는 자리.</summary>
    public static string PathOf(string cache) => TableCache.PathFor(cache);

    /// <summary>앱 옆에 실어 둔 원본 대본 — 게임 파일을 한 번 떠서 앱과 함께 싣는다.</summary>
    public static string BundledPath => BundledPathOf(CacheName);

    /// <summary>그 책의 실어 둔 원본 자리.</summary>
    /// <remarks>파일 이름은 ASCII 다(<c>disev.json</c> · <c>story0.json</c> — <see cref="TableCache.FileNameOf"/>).</remarks>
    public static string BundledPathOf(string cache) =>
        System.IO.Path.Combine(AppContext.BaseDirectory, TableCache.FileNameOf(cache) + ".json");

    /// <summary>파트 수. 274 다.</summary>
    public int Count => _parts.Count;

    /// <summary>고친 파트가 하나라도 있는지.</summary>
    public bool HasChanges => _edited.Contains(true);

    /// <summary>그 파트를 고쳤는지.</summary>
    public bool IsEdited(int index) => index >= 0 && index < _edited.Count && _edited[index];

    /// <summary>그 파트의 알맹이. 밖에서 고치지 못하게 베껴 준다.</summary>
    public byte[] Part(int index) =>
        index >= 0 && index < _parts.Count ? (byte[])_parts[index].Clone()
        // 발견 대본 책이면 사람이 지어 넣은 발견물(UserDiscoveries, 2000~)의 장면도 낸다 — 파일에는 안 적는다.
        : _cache == CacheName && UserDiscoveries.ScenePart(index) is { } user ? user : [];

    /// <summary>그 파트가 있는지 — 파일에 든 것과, 발견 대본 책이면 사람이 지어 넣은 발견물의 장면.</summary>
    public bool Has(int index) =>
        index >= 0 && (index < _parts.Count || _cache == CacheName && UserDiscoveries.ScenePart(index) != null);

    /// <summary>줄 나무로 적은 파트 하나를 바이트로 굽는다 — 사람이 지어 넣은 발견물의 장면(<see cref="UserDiscoveries.Compile"/>)이 쓴다.</summary>
    public static byte[]? Compile(Entry entry, out string error) => Join(entry, out error);

    /// <summary>줄 나무로 적은 파트들로 책을 짓는다 — 파일에는 안 적는다. 사람이 지은 퀘스트(<see cref="UserQuests"/>)가 쓴다.</summary>
    public static DisevBook? FromParts(List<Entry> rows, string cache)
    {
        LastError = "";
        return FromEntries(rows, "", cache);
    }

    /// <summary>그 파트를 갈아 끼운다. 적어 두는 것은 <see cref="Save"/> 가 한다.</summary>
    public void Replace(int index, byte[] data)
    {
        if (index < 0 || index >= _parts.Count || data.Length == 0) return;
        if (_parts[index].AsSpan().SequenceEqual(data)) return;

        _parts[index] = (byte[])data.Clone();
        _edited[index] = true;
    }

    /// <summary>
    /// 대본을 연다. 적어 둔 것이 있으면 그것을, 없으면 앱에 실린 원본을 적고 그것을.
    /// </summary>
    public static DisevBook? Open(string cache = CacheName)
    {
        LastError = "";
        // 사람이 지은 퀘스트 — 파일이 아니라 퀘스트 폴더에서 굽는다.
        if (UserQuests.IsQuest(cache)) return UserQuests.Book(cache);

        // 판 1 은 버리지 않고 옮겨 적는다 — 사람이 고쳐 둔 대본이 들어 있을 수 있다.
        var cached = TableCache.Read<Snapshot>(cache);
        // 판이 알맹이 모양 판보다 높아도 읽는다 — 원본에 없는 대본(작위 따위)은 고칠 때 판을 올려 왔는데(작위 판 16~18),
        // 예전에는 여기서 버리고 앱 옆의 실은 JSON 을 찾다 못 찾아 책이 통째로 안 열렸다(작위가 더 안 올랐다).
        if (cached is { Version: >= 1 } && cached.Data.Parts.Count > 0)
        {
            var book = FromEntries(cached.Data.Parts, cached.Stamp, cache);
            if (book != null && cached.Version < SnapshotVersion) book.Write();
            return book;
        }

        return Reset(cache);
    }

    /// <summary>
    /// 앱에 실린 원본 대본을 <c>발견이벤트.json</c> 에 적고 그것을 연다.
    /// </summary>
    /// <remarks>적어 둔 것이 있어도 <b>덮어쓴다</b> — 「원본에서 다시 뜨기」가 이 길이다.</remarks>
    public static DisevBook? Reset(string cache = CacheName)
    {
        LastError = "";
        if (ReadBundle(cache) is not { } bundle) return null;

        var book = FromEntries(bundle.Data.Parts, bundle.Stamp, cache);
        book?.Write();
        book?.Keep();
        return book;
    }

    /// <summary>
    /// 게임 폴더의 <b>CDS 아카이브에서 책을 떠서</b> 적어 두고 연다 — 실어 둔 JSON 이 없는 책(새 주인공의 개인 이야기
    /// 여덟)을 처음 굽는 길이고, 편집기의 「게임 CDS 에서 다시 뜨기」도 이 길이다.
    /// </summary>
    /// <param name="cdsPath">게임 폴더의 <c>PEX.CDS</c> 따위.</param>
    /// <param name="cache">적어 둘 이름(<see cref="Books"/> 의 첫 칸).</param>
    /// <remarks>적어 둔 것이 있어도 <b>덮어쓴다</b>. 못 읽으면 null 이고 까닭은 <see cref="LastError"/> 다.</remarks>
    public static DisevBook? FromArchive(string cdsPath, string cache)
    {
        LastError = "";
        if (DisevArchive.Open(cdsPath) is not { } archive)
        {
            LastError = DisevArchive.LastError;
            return null;
        }

        var parts = new List<byte[]>(archive.PartCount);
        for (int i = 0; i < archive.PartCount; i++) parts.Add(archive.Part(i));
        if (parts.Count == 0)
        {
            LastError = $"{cdsPath} 에 파트가 없습니다";
            return null;
        }

        var book = new DisevBook(parts, "", cache);
        book.Write();
        book.Keep();
        return book;
    }

    /// <summary>
    /// 파트 하나짜리 <b>빈 책</b>을 지어 적어 두고 연다 — 시나리오의 이야기 책을 처음 만들 때다. 원본에 없는 길이다.
    /// </summary>
    /// <remarks>적어 둔 것이 있어도 <b>덮어쓴다</b>.</remarks>
    public static DisevBook? CreateBlank(string cache)
    {
        LastError = "";
        if (BlankPart(0) is not { } part) return null;
        var book = new DisevBook([part], "", cache);
        book.Write();
        return book;
    }

    /// <summary>
    /// 본보기 파트 — 슬롯 하나에 「건물 11 에 들면 대사 한 줄을 하고 다음 단계로」가 든다.
    /// </summary>
    /// <remarks>
    /// 조건을 비워 두면 사건마다 늘 걸려, 책을 든 주인공이 어디를 가든 빈 장면이 돈다. 그래서 본보기는 조건을 하나 걸고
    /// 단계를 올려(<c>06 4D</c>) 한 번만 돌게 해 둔다 — 고쳐 쓰라고 둔 것이다.
    /// </remarks>
    private static byte[]? BlankPart(int index)
    {
        var entry = new Entry(index, index, [new SlotEntry(0, 1)],
        [
            [
                new DisevLine { Call = DisevCall.InBuilding, Args = new JsonObject { ["Building"] = 11 } },
                new DisevLine { Call = DisevCall.End },
            ],
            [
                new DisevLine { Call = DisevCall.Say, Args = new JsonObject { ["Text"] = "（대사를　적는다）" } },
                new DisevLine { Call = DisevCall.NextStep },
                new DisevLine { Call = DisevCall.End },
            ],
        ]);
        if (Join(entry, out string why) is { } data && DisevPart.Parse(data, out why) != null) return data;
        LastError = $"빈 파트를 못 지었습니다 — {why}";
        return null;
    }

    /// <summary>책 끝에 본보기 파트를 하나 붙인다. 붙인 파트의 번호를 돌려주고, 못 지었으면 -1 이다.</summary>
    /// <remarks>이야기 책은 단계 카운터가 곧 파트 번호라(<see cref="Discovery.StoryLog"/>) 끝에만 붙인다.</remarks>
    public int AddPart()
    {
        LastError = "";
        if (BlankPart(_parts.Count) is not { } part) return -1;
        _parts.Add(part);
        _edited.Add(true);
        return _parts.Count - 1;
    }

    /// <summary>
    /// 그 파트에 슬롯을 하나 더한다 — 조건 덩이와 본문 덩이가 끝(FF)만 든 채로 붙는다.
    /// </summary>
    /// <remarks>슬롯은 앞에서부터 처음 통과하는 하나가 돈다. 새 슬롯은 맨 뒤라, 앞의 것이 다 안 맞을 때 걸린다.</remarks>
    public bool AddSlot(int index)
    {
        LastError = "";
        if (index < 0 || index >= _parts.Count) return false;
        if (DisevPart.Parse(_parts[index], out string why) is not { } part)
        {
            LastError = why;
            return false;
        }

        var starts = part.ChunkStarts;
        var chunks = DisevTree.BuildPart(part);
        var slots = part.Slots.Select(s => new SlotEntry(IndexOf(starts, s.Condition), IndexOf(starts, s.Body))).ToList();
        slots.Add(new SlotEntry(chunks.Count, chunks.Count + 1));
        chunks.Add([new DisevLine { Call = DisevCall.End }]);
        chunks.Add([new DisevLine { Call = DisevCall.End }]);

        if (Join(new Entry(index, part.Step, slots, chunks), out why) is not { } data || DisevPart.Parse(data, out why) == null)
        {
            LastError = why;
            return false;
        }
        _parts[index] = data;
        _edited[index] = true;
        return true;
    }

    /// <summary>앱 옆에 실린 원본 대본을 읽는다. 없거나 깨졌으면 null 이고 까닭은 <see cref="LastError"/> 다.</summary>
    private static TableCache.Cached<Snapshot>? ReadBundle(string cache)
    {
        string path = BundledPathOf(cache);
        try
        {
            if (!File.Exists(path))
            {
                LastError = $"앱 폴더에 {cache}.json 이 없습니다 ({path})";
                return null;
            }

            var bundle = JsonSerializer.Deserialize<TableCache.Cached<Snapshot>>(File.ReadAllText(path));
            if (bundle?.Data is { Parts.Count: > 0 }) return bundle;
            LastError = $"앱에 실린 {cache}.json 이 비었습니다";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            LastError = $"앱에 실린 {cache}.json 을 못 읽었습니다 — {ex.Message}";
        }
        return null;
    }

    /// <summary>고친 것을 적어 둔다.</summary>
    public void Save()
    {
        Write();
        Keep();
        for (int i = 0; i < _edited.Count; i++) _edited[i] = false;
    }

    // ── 깐 게임에서 고친 대본 지키기 ────────────────────────────────────────
    //
    // 깐 게임은 설치 폴더(…\current\exe-tables)의 책을 읽고 쓰는데, Velopack 업데이트가 그 폴더째 바꾼다 — 이벤트 편집기로
    // 고쳐 둔 대본이 업데이트 때 말없이 사라졌다. 그래서 사람이 적은 때(저장 · 원본에서 다시 뜨기)만 사용자 폴더에 한 벌과
    // 그때의 앱 판을 남겨 두고, 판이 바뀐 뒤 처음 켤 때 새로 실린 책과 견준다(CheckKept). 같으면 말없이 새 책을 쓰고,
    // 다르면 물어본다(요청). 판이 같은 동안은 설치 폴더의 책이 곧 고친 책이라 할 일이 없다. 개발 중(저장소 exe-tables)은 안 한다.

    /// <summary>깐 게임인지 — 표 자리가 Velopack 설치 폴더(<c>…\current\exe-tables</c>, 곁에 Update.exe) 안이면.</summary>
    private static bool Installed =>
        new DirectoryInfo(TableCache.Folder).Parent is { Name: "current", Parent: { } root }
        && File.Exists(Path.Combine(root.FullName, "Update.exe"));

    /// <summary>고친 책을 지켜 두는 자리.</summary>
    private static string KeptFolder =>
        UserDataFolder.Combine("disev-kept");

    private static string KeptPathOf(string cache) => Path.Combine(KeptFolder, TableCache.FileNameOf(cache) + ".json");
    private static string KeptVersionPathOf(string cache) => KeptPathOf(cache) + ".version";

    /// <summary>지금 앱의 판 — 릴리즈 빌드가 태그 번호로 박는다.</summary>
    private static string AppVersion =>
        typeof(DisevBook).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            is [System.Reflection.AssemblyInformationalVersionAttribute v, ..] ? v.InformationalVersion : "";

    /// <summary>사람이 적은 책을 사용자 폴더에 한 벌 남긴다 — 깐 게임만.</summary>
    private void Keep()
    {
        if (!Installed) return;
        try
        {
            Directory.CreateDirectory(KeptFolder);
            File.Copy(PathOf(_cache), KeptPathOf(_cache), overwrite: true);
            File.WriteAllText(KeptVersionPathOf(_cache), AppVersion);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// 업데이트 뒤 처음 켤 때 — 지켜 둔 책(고친 대본)이 새로 실린 책과 다르면 <paramref name="askReplace"/> 로 묻는다.
    /// 같으면 지켜 둔 것을 지우고 새 책을 쓴다. 바꾼다고 하면 지켜 둔 것을 백업 파일로 옮기고 새 책을 쓴다. 안 바꾼다고 하면
    /// 고친 책을 설치 폴더에 도로 놓고 <paramref name="snoozeDays"/> 동안 안 묻는다(그동안도 고친 책을 도로 놓는다).
    /// </summary>
    /// <param name="askReplace">책 이름과 백업 자리를 받아 「새 대본으로 바꾼다」면 true.</param>
    /// <param name="snoozedUntil">안 묻는 끝날. 지났거나 없으면 묻는다.</param>
    /// <param name="snooze">「안 바꾼다」를 고른 때 부른다 — 끝날을 적어 둔다.</param>
    public static void CheckKept(Func<string, string, bool> askReplace, DateTime? snoozedUntil, Action snooze)
    {
        if (!Installed) return;
        foreach (var (cache, title, _) in Books)
        {
            string kept = KeptPathOf(cache);
            try
            {
                if (!File.Exists(kept)) continue;
                string version = File.Exists(KeptVersionPathOf(cache)) ? File.ReadAllText(KeptVersionPathOf(cache)).Trim() : "";
                if (version == AppVersion) continue;   // 업데이트가 없었다 — 설치 폴더의 책이 곧 고친 책이다

                string shipped = PathOf(cache);
                if (SameParts(kept, shipped))
                {
                    File.Delete(kept);
                    File.Delete(KeptVersionPathOf(cache));
                    continue;
                }

                if (snoozedUntil is { } until && DateTime.Now < until)
                {
                    File.Copy(kept, shipped, overwrite: true);
                    continue;
                }

                string backup = Path.Combine(KeptFolder, $"{TableCache.FileNameOf(cache)}-backup-{DateTime.Now:yyyyMMdd-HHmmss}.json");
                if (askReplace(title, backup))
                {
                    File.Move(kept, backup);
                    File.Delete(KeptVersionPathOf(cache));
                }
                else
                {
                    File.Copy(kept, shipped, overwrite: true);
                    snooze();
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>두 책 파일의 파트가 바이트까지 다 같은지. 하나라도 못 읽으면 다른 것으로 친다.</summary>
    private static bool SameParts(string a, string b)
    {
        static List<byte[]>? Parts(string path)
        {
            try
            {
                var bundle = JsonSerializer.Deserialize<TableCache.Cached<Snapshot>>(File.ReadAllText(path));
                if (bundle?.Data is not { Parts.Count: > 0 } data) return null;
                var parts = new List<byte[]>();
                foreach (var row in data.Parts.OrderBy(r => r.Index))
                    if (Join(row, out _) is { Length: > 0 } bytes) parts.Add(bytes); else return null;
                return parts;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
        }
        if (Parts(a) is not { } left || Parts(b) is not { } right || left.Count != right.Count) return false;
        for (int i = 0; i < left.Count; i++)
            if (!left[i].AsSpan().SequenceEqual(right[i])) return false;
        return true;
    }

    /// <summary>
    /// 그 파트를 <b>앱에 실린 원본</b>에서 도로 가져온다. 원본을 못 읽으면 아무 일도 없다.
    /// </summary>
    public bool Restore(int index)
    {
        LastError = "";
        if (index < 0 || index >= _parts.Count) return false;
        if (ReadBundle(_cache) is not { } bundle) return false;

        if (bundle.Data.Parts.FirstOrDefault(p => p.Index == index) is not { } entry)
        {
            LastError = $"실린 원본에 파트 {index} 가 없습니다";
            return false;
        }
        if (Join(entry, out string why) is not { Length: > 0 } data)
        {
            LastError = $"실린 원본의 파트 {index} 가 깨졌습니다 — {why}";
            return false;
        }

        _parts[index] = data;
        _edited[index] = true;      // 적어 둔 책과 달라졌으니 저장할 거리가 있다
        return true;
    }

    private static DisevBook? FromEntries(List<Entry> rows, string stamp, string cache = CacheName)
    {
        var parts = new List<byte[]>(rows.Count);
        foreach (var row in rows.OrderBy(r => r.Index))
        {
            if (Join(row, out string why) is not { Length: > 0 } data)
            {
                LastError = $"{cache}.json 의 파트 {row.Index} 가 깨졌습니다 — {why}";
                return null;
            }
            parts.Add(data);
        }
        return new DisevBook(parts, stamp, cache);
    }

    /// <summary>
    /// 파트를 덩이로 가른다. 되짜서 <b>한 바이트도 안 같으면</b> 통째 <c>Hex</c> 로 둔다.
    /// </summary>
    /// <remarks>
    /// 머리말 뒤와 첫 덩이 사이에 틈이 있거나 뼈대가 안 읽히는 파트는 덩이로 적으면
    /// 되짤 때 틈이 사라진다. 원본을 잃느니 통째로 적는다.
    /// </remarks>
    private static Entry Split(int index, byte[] data)
    {
        var whole = new Entry(index, Hex: DisevScript.Hex(data));
        if (DisevPart.Parse(data, out _) is not { } part || part.ChunkStarts[0] != part.HeaderEnd)
            return whole;

        var starts = part.ChunkStarts;
        var entry = new Entry(
            index,
            part.Step,
            part.Slots.Select(s => new SlotEntry(IndexOf(starts, s.Condition), IndexOf(starts, s.Body))).ToList(),
            DisevTree.BuildPart(part));

        if (Join(entry, out _) is not { } back) return whole;
        if (back.AsSpan().SequenceEqual(data)) return entry;

        // 원본과 바이트가 다른 것은 <b>화자를 번호로 바꿔서</b>일 수 있다(이름 글자 → #213 · $5) — 그건 일부러 잃는 것이다.
        // 다시 구운 것을 한 번 더 풀어 구워도 그대로면(더 잃는 것이 없으면) 덩이로 적는다. 아니면 원본을 통째로 남긴다.
        return DisevPart.Parse(back, out _) is { } again
               && Join(entry with { Chunks = DisevTree.BuildPart(again) }, out _) is { } twice
               && twice.AsSpan().SequenceEqual(back)
            ? entry : whole;
    }

    /// <summary>
    /// 줄 나무로 고친 덩이들로 그 파트를 다시 짓는다 — 슬롯·단계는 <paramref name="part"/> 그대로, 라벨·점프는 새로 셈한다.
    /// </summary>
    /// <remarks>편집기가 명령을 넣고 뺄 때 쓴다. 바이트를 그 자리에 끼우면 덩이 밖으로 뛰는 이동이 어긋난다.</remarks>
    public static byte[]? JoinChunks(DisevPart part, List<List<DisevLine>> chunks, out string error)
    {
        var starts = part.ChunkStarts;
        var entry = new Entry(0, part.Step,
            part.Slots.Select(s => new SlotEntry(IndexOf(starts, s.Condition), IndexOf(starts, s.Body))).ToList(),
            chunks);
        return Join(entry, out error);
    }

    private static int IndexOf(IReadOnlyList<int> list, int value)
    {
        for (int i = 0; i < list.Count; i++)
            if (list[i] == value) return i;
        return -1;
    }

    /// <summary>
    /// 덩이들을 이어 파트를 짓는다 — 머리말의 슬롯 오프셋은 덩이 길이로 다시 셈한다.
    /// </summary>
    private static byte[]? Join(Entry entry, out string error)
    {
        error = "";
        if (entry.Hex != null)
        {
            if (DisevScript.ParseHex(entry.Hex) is { Length: > 0 } whole) return whole;
            error = "Hex 를 못 읽었습니다";
            return null;
        }

        if (entry.Step is not { } step || entry.Slots is not { Count: > 0 } slots || entry.Chunks is not { Count: > 0 } chunks)
        {
            error = "Step · Slots · Chunks 가 다 있어야 합니다";
            return null;
        }

        int headerEnd = 4 + slots.Count * 4;
        var output = new List<byte>(headerEnd + 1024);
        output.AddRange(new byte[headerEnd]);

        // 라벨은 파트 전체에서 찾는다 — 절대 이동(30 1D)이 덩이를 건너 뛴다.
        if (DisevTree.FlattenPart(chunks, headerEnd, out string why) is not { } pieces)
        {
            error = why;
            return null;
        }

        var at = new int[chunks.Count];
        for (int i = 0; i < chunks.Count; i++)
        {
            if (pieces[i].Length == 0)
            {
                error = $"덩이 {i} 가 비었습니다";
                return null;
            }
            at[i] = output.Count;
            output.AddRange(pieces[i]);
        }

        if (output.Count > 0xFFFF + 4)
        {
            error = $"파트가 너무 큽니다({output.Count}바이트)";
            return null;
        }

        var result = output.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(result, (ushort)step);
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(2), (ushort)slots.Count);
        for (int i = 0; i < slots.Count; i++)
        {
            var (condition, body) = (slots[i].Condition, slots[i].Body);
            if (condition < 0 || condition >= chunks.Count || body < 0 || body >= chunks.Count)
            {
                error = $"슬롯 {i} 가 없는 덩이를 가리킵니다";
                return null;
            }
            BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(4 + i * 4), (ushort)(at[condition] - 4));
            BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(6 + i * 4), (ushort)(at[body] - 4));
        }
        return result;
    }

    private void Write()
    {
        var rows = new List<Entry>(_parts.Count);
        for (int i = 0; i < _parts.Count; i++) rows.Add(Split(i, _parts[i]));

        string source = Books.FirstOrDefault(b => b.Cache == _cache).Source ?? "DISEV.CDS";
        TableCache.Write(_cache, new TableCache.Cached<Snapshot>(
            _stamp, new Snapshot(rows), source, SnapshotVersion));
    }
}
