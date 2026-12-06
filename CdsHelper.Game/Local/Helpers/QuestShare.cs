using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace CdsHelper.Game.Local.Helpers;

/// <summary>
/// 추가 퀘스트 공유 — 내보내기 파일(<c>.cdsquest</c>)을 커스텀 발견물과 같은 받는 곳(<c>tools/stats-worker/src/shares.js</c>)에
/// 갈래 「quest」로 올리고, 남이 올린 퀘스트 목록을 받아 내려받는다. 원본에 없는 것이다.
/// </summary>
/// <remarks>
/// 지우기 · 신고 · 좋아요 · 판 이력은 UUID 만 보므로 발견물 쪽(<see cref="DiscoveryShare"/>)을 그대로 쓴다.
/// 받는 곳이 아직 갈래를 모르면(워커를 안 올렸으면) 목록 답에 <c>kind</c> 가 없다 — 그때는 올리지 않는다. 예전 받는 곳에 올리면
/// 발견물로 섞여 예전 게임이 받다가 틀린다.
/// </remarks>
public static class QuestShare
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>파일 하나 한도 — 퀘스트는 글뿐이라 넉넉하다(받는 곳 한도는 8MB).</summary>
    public const long MaxFileBytes = 2L * 1024 * 1024;

    /// <summary>올라온 퀘스트 한 줄.</summary>
    public sealed record Shared(string Uuid, string Title, string Author, string License, string Summary, int Steps,
                                long Size, string Version, string UpdatedAt, int Revision, int Downloads, bool Mine,
                                int Likes, bool Liked);

    /// <summary>이 PC 가 아는 공유 상태(퀘스트 폴더의 <c>share.json</c>).</summary>
    /// <param name="Mine">내가 올린 것인지. 거짓이면 받은 남의 것이라 고칠 수 없다(복제해서 고친다).</param>
    public sealed record LocalState(bool Mine, int Rev, string Hash);

    private static string StatePath(string uuid) => Path.Combine(UserQuests.Folder, uuid, UserQuests.StateFile);

    /// <summary>그 퀘스트의 공유 상태. 올리거나 받은 적 없으면 null.</summary>
    public static LocalState? StateOf(string uuid)
    {
        try { return File.Exists(StatePath(uuid)) ? JsonSerializer.Deserialize<LocalState>(File.ReadAllText(StatePath(uuid))) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    /// <summary>공유 상태를 적는다 — 퀘스트 폴더가 없으면 안 적는다.</summary>
    public static void SetState(string uuid, LocalState state)
    {
        try
        {
            if (Directory.Exists(Path.Combine(UserQuests.Folder, uuid))) File.WriteAllText(StatePath(uuid), JsonSerializer.Serialize(state, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>공유 상태를 지운다.</summary>
    public static void ClearState(string uuid)
    {
        try { File.Delete(StatePath(uuid)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>받은 남의 퀘스트인지 — 고칠 수 없다.</summary>
    public static bool IsOthers(string uuid) => StateOf(uuid) is { Mine: false };

    /// <summary>알맹이 셈(퀘스트가 없으면 빈 글).</summary>
    public static string ContentHash(string uuid) => UserQuests.ByUuid(uuid) is { } q ? UserQuests.ContentHash(q) : "";

    /// <summary>내가 올린 것인데 올린 뒤 고친 것이 있는지.</summary>
    public static bool ChangedSinceUpload(string uuid) =>
        StateOf(uuid) is { Mine: true } state && state.Hash.Length > 0 && state.Hash != ContentHash(uuid);

    private static HttpClient Client(int seconds) => new() { Timeout = TimeSpan.FromSeconds(seconds) };

    /// <summary><see cref="List"/> 가 null 을 냈을 때 그 까닭.</summary>
    public static string ListFailure { get; private set; } = "";

    /// <summary>올라온 퀘스트 목록(새로 고친 차례). 못 받거나 받는 곳이 퀘스트 공유를 모르면 null — 까닭은 <see cref="ListFailure"/>.</summary>
    public static async Task<List<Shared>?> List()
    {
        string url = BugReport.Url;
        ListFailure = Lang.T("이 버전에서는 공유할 수 없습니다(개발 빌드).");
        if (url.Length == 0) return null;
        try
        {
            using var http = Client(15);
            using var reply = await http.GetAsync($"{url}/v1/shares?kind=quest&install={Uri.EscapeDataString(PlayStats.InstallId())}");
            if (!reply.IsSuccessStatusCode) { ListFailure = ServerReply.Why(reply.StatusCode); return null; }
            using var doc = JsonDocument.Parse(await reply.Content.ReadAsStringAsync());
            if (!doc.RootElement.TryGetProperty("kind", out var kind) || kind.GetString() != "quest")
            {
                ListFailure = Lang.T("받는 곳이 아직 퀘스트 공유를 지원하지 않습니다 — 업데이트를 기다려 주세요.");
                return null;
            }
            var list = new List<Shared>();
            foreach (var s in doc.RootElement.GetProperty("shares").EnumerateArray())
            {
                string Str(string key) => s.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                long Num(string key) => s.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;
                bool Flag(string key) => s.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;
                // 퀘스트는 발견물 줄의 갈래(category) 칸에 단계 수를 싣는다.
                list.Add(new Shared(Str("uuid"), Str("name"), Str("author"), Str("license"), Str("description"), (int)Num("category"),
                                    Num("size"), Str("version"), Str("updated_at"), (int)Num("rev"), (int)Num("downloads"),
                                    Flag("mine"), (int)Num("likes"), Flag("liked")));
            }
            return list;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            ListFailure = ServerReply.Why(ex);
            return null;
        }
    }

    /// <summary>그 퀘스트를 올린다 — 이미 올린 것이면 새 버전으로 바뀐다. 잘 됐으면 null, 아니면 알릴 까닭.</summary>
    public static async Task<string?> Upload(string uuid, string note = "")
    {
        string url = BugReport.Url;
        if (url.Length == 0) return "이 버전에서는 공유할 수 없습니다(개발 빌드).";
        if (UserQuests.ByUuid(uuid) is not { } q) return "그 퀘스트가 없습니다";
        // 받는 곳이 퀘스트를 아는지 먼저 본다 — 모르는 곳에 올리면 발견물로 섞인다.
        var listed = await List();
        if (listed == null) return ListFailure;

        string temp = Path.Combine(Path.GetTempPath(), $"cds-share-{Guid.NewGuid():N}.cdsquest");
        try
        {
            if (UserQuests.Export(uuid, temp) is { } why) return $"파일을 만들지 못했습니다 — {why}";
            byte[] file = await File.ReadAllBytesAsync(temp);
            if (file.Length > MaxFileBytes) return $"파일이 {MaxFileBytes / 1024 / 1024}MB 를 넘습니다.";
            var meta = new
            {
                v = 1, kind = "quest", install = PlayStats.InstallId(), version = PlayStats.Version, uuid = q.Uuid, name = q.Title,
                category = q.Steps.Count, author = q.Author, license = q.License,
                description = q.Summary.Length > 300 ? q.Summary[..300] : q.Summary,
                hasMovie = false, official = false,
                note = note.Trim().Length > 200 ? note.Trim()[..200] : note.Trim(),
            };
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent(JsonSerializer.Serialize(meta, Json), Encoding.UTF8), "\"meta\"");
            var fileContent = new ByteArrayContent(file);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
            form.Add(fileContent, "\"file\"", "\"quest.cdsquest\"");

            using var http = Client(60);
            using var reply = await http.PostAsync(url + "/v1/shares", form);
            if (reply.IsSuccessStatusCode)
            {
                int rev = 0;
                try
                {
                    using var doc = JsonDocument.Parse(await reply.Content.ReadAsStringAsync());
                    if (doc.RootElement.TryGetProperty("rev", out var r) && r.ValueKind == JsonValueKind.Number) rev = r.GetInt32();
                }
                catch (JsonException) { }
                SetState(uuid, new LocalState(true, rev, ContentHash(uuid)));
                return null;
            }
            return (int)reply.StatusCode switch
            {
                403 => "다른 분이 이미 올린 퀘스트입니다 — 처음 올린 분만 고쳐 올릴 수 있습니다.",
                409 => "같은 번호의 발견물이 이미 올라와 있습니다.",
                413 => "파일이 너무 큽니다.",
                429 => "오늘 올릴 수 있는 수를 넘었습니다 — 내일 다시 올려 주세요.",
                503 => ServerReply.Why(reply.StatusCode),
                _ => $"올리지 못했습니다(응답 {(int)reply.StatusCode}).",
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            return $"올리지 못했습니다 — {ex.Message}";
        }
        finally
        {
            try { File.Delete(temp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>파일을 내려받아 임시 파일로 둔다 — 그 자리, 못 받으면 null. 다 쓰면 부른 쪽이 지운다.</summary>
    public static async Task<string?> Download(string uuid)
    {
        string url = BugReport.Url;
        if (url.Length == 0) return null;
        try
        {
            using var http = Client(60);
            using var reply = await http.GetAsync($"{url}/v1/shares/{uuid}/file");
            if (!reply.IsSuccessStatusCode) return null;
            string path = Path.Combine(Path.GetTempPath(), $"cds-share-{Guid.NewGuid():N}.cdsquest");
            await File.WriteAllBytesAsync(path, await reply.Content.ReadAsByteArrayAsync());
            return path;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
