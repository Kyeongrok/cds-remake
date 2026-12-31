using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CdsHelper.Game.Engine.Disev;
using CdsHelper.Support.Local.Helpers;

namespace CdsHelper.Game.Local.Helpers;

/// <summary>
/// 사람이 지어 넣는 퀘스트 — 원본에 없는 것이다(요청). 백동수편 같은 모드의 퀘스트처럼 <b>단계</b>마다
/// 조건(어느 도시 · 건물에 들거나 바다로 나섬, 연도, 무계약, 아이템)이 맞으면 대사와 일(금화 · 명성 · 아이템 · 싸움)이 돌고
/// 다음 단계로 넘어간다. 단계마다 기한을 걸 수 있고, 넘기면 퀘스트가 실패한다.
/// </summary>
/// <remarks>
/// <c>%APPDATA%\CdsHelper\quests\{UUID}\quest.json</c> 에 한 벌씩 둔다 — 업데이트해도 남는다.
/// <code>
///   책      퀘스트 하나가 이야기 책 하나다(「퀘스트:{UUID}」). 단계 i 가 파트 i 로 구워지고, 전역 대본(StoryLog.GlobalBooks)과
///           같은 길로 돈다 — 건물에 들 때 · 도시에 들고 날 때. 진행은 이야기 카운터(Player.StoryProgress)라 세이브에 남는다
///   끝      마지막 단계를 마치면 책을 닫는다(04) — 「완료」
///   실패    「[실패]」 줄이나 기한 넘김은 카운터를 단계 수로 건너뛴다(58) — 책에 없는 파트라 더는 안 돈다 — 「실패」
///   기한    대본 칸 43(퀘스트 남은 기한, 책마다 따로)에 날수를 넣는다. 그 단계의 첫 슬롯이 「43 ≤ 0」을 보고 실패로 보낸다
/// </code>
/// 모드 「추가 퀘스트」를 켰을 때만 돈다.
/// </remarks>
public static class UserQuests
{
    /// <summary>파일 모양 판 — 더 높은 판이 적은 파일은 불러오지 않는다.</summary>
    public const int FormatVersion = 1;

    /// <summary>책 이름 머리 — 「퀘스트:{UUID}」.</summary>
    public const string CachePrefix = "퀘스트:";

    /// <summary>대본 칸 — 퀘스트 남은 기한(일). 책마다 따로 든다(<see cref="DeadlineKey"/>). 원본에 없는 칸이다.</summary>
    public const int DeadlineStat = 43;

    /// <summary>기한이 없을 때 대본 칸 43 이 내는 값 — 「≤ 0」에 안 걸리게 넉넉히.</summary>
    public const int NoDeadline = 99999;

    /// <summary>단계가 이야기 책에 들 때 조건을 보는 사건.</summary>
    /// <remarks>「building」 건물에 들어섬 · 「city」 도시에 들어섬 · 「sea」 도시를 나서 바다로.</remarks>
    public static readonly (string Kind, string Name)[] Triggers =
    [
        ("building", "건물에 들어설 때"),
        ("city", "도시에 들어설 때"),
        ("sea", "도시를 나서 바다로 나갈 때"),
    ];

    /// <summary>단계 하나.</summary>
    /// <param name="Title">퀘스트 일지에 보일 이 단계의 할 일(「키프로스로 가라」 따위).</param>
    /// <param name="Trigger"><see cref="Triggers"/> 의 갈래.</param>
    /// <param name="City">도시 번호. 바다로 나설 때는 나선 도시다. −1 이면 아무 도시나.</param>
    /// <param name="Building">건물 코드(<see cref="Trigger"/> 가 building 일 때). −1 이면 아무 건물이나.</param>
    /// <param name="YearFrom">이 해부터. 0 이면 따지지 않는다.</param>
    /// <param name="YearTo">이 해까지. 0 이면 따지지 않는다.</param>
    /// <param name="NoContract">후원자와 계약하지 않았을 때만.</param>
    /// <param name="NeedItem">지니고 있어야 하는 아이템(번호, 사람이 지은 것은 UUID). 비우면 따지지 않는다.</param>
    /// <param name="Days">이 단계의 기한(일) — 앞 단계를 마친 날부터 센다. 0 이면 기한이 없다. 첫 단계에는 안 쓴다.</param>
    /// <param name="FailText">기한을 넘겼을 때 알릴 글. 비우면 기본 글.</param>
    /// <param name="Lines">대사와 일. 「[아니오]」 · 「[놓쳤을 때]」 아래는 그 갈래다.</param>
    public sealed record Step(
        string Title, string Trigger, int City, int Building, int YearFrom, int YearTo, bool NoContract,
        string NeedItem, int Days, string FailText, List<UserDiscoveries.SceneLine> Lines);

    /// <summary>퀘스트 한 벌.</summary>
    /// <param name="Summary">공유 목록 · 일지에 보일 줄거리.</param>
    /// <param name="Fleets">「[해전]」 줄이 쓰는 사람이 지은 함대 — 저장할 때 베껴 담는다(<see cref="SeaTerms.Embed"/>).</param>
    public sealed record Quest(
        string Uuid, string Title, string Summary, List<Step> Steps,
        string Author = "", string License = UserDiscoveries.DefaultLicense, int Version = FormatVersion,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        List<Support.Local.Models.Fleet>? Fleets = null);

    /// <summary>모아 둔 자리.</summary>
    public static string Folder => UserDataFolder.Combine("quests");

    private const string EntryFile = "quest.json";

    /// <summary>공유 상태 파일(<see cref="QuestShare"/>) — 내보내기 파일에는 안 담긴다.</summary>
    internal const string StateFile = "share.json";

    private static readonly JsonSerializerOptions Pretty = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static List<Quest>? _all;
    private static readonly Dictionary<string, DisevBook?> Books = [];

    /// <summary>더하거나 고치거나 지웠을 때.</summary>
    public static event Action? Changed;

    /// <summary>
    /// 사용자에게 내놓았는지 — 아직 감춰 둔다(요청 2026-12-06). 거짓이면 모드 창에 「추가 퀘스트」 칸이 안 서고,
    /// 도시락 줄도 숨고, 지어 둔 퀘스트도 게임에서 안 돈다. 내놓을 때 참으로 바꾼다.
    /// </summary>
    public const bool Released = false;

    /// <summary>모드 「추가 퀘스트」(내놓았을 때만).</summary>
    public static bool On => Released && Settings.GameSettings.ExtraQuests;

    /// <summary>지어 둔 것 전부(모드와 상관없이) — 이름 차례.</summary>
    public static IReadOnlyList<Quest> All
    {
        get
        {
            if (_all != null) return _all;
            var list = new List<Quest>();
            try
            {
                if (Directory.Exists(Folder))
                    foreach (string dir in Directory.GetDirectories(Folder))
                    {
                        string path = Path.Combine(dir, EntryFile);
                        if (!File.Exists(path)) continue;
                        try
                        {
                            if (JsonSerializer.Deserialize<Quest>(File.ReadAllText(path)) is { Uuid.Length: > 0 } q)
                                list.Add(Normalized(q));
                        }
                        catch (JsonException) { }
                    }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return _all = [.. list.OrderBy(q => q.Title, StringComparer.CurrentCulture)];
        }
    }

    /// <summary>그 UUID 의 퀘스트. 없으면 null.</summary>
    public static Quest? ByUuid(string uuid) => All.FirstOrDefault(q => q.Uuid == uuid);

    /// <summary>빈 칸(null)을 채운다 — 손으로 고친 파일이나 옛 파일.</summary>
    private static Quest Normalized(Quest q) => q with
    {
        Title = q.Title ?? "",
        Summary = q.Summary ?? "",
        Author = q.Author ?? "",
        License = q.License ?? UserDiscoveries.DefaultLicense,
        Steps = [.. (q.Steps ?? []).Where(s => s != null).Select(s => s with
        {
            Title = s.Title ?? "", Trigger = s.Trigger ?? "building", NeedItem = s.NeedItem ?? "", FailText = s.FailText ?? "",
            Lines = [.. (s.Lines ?? []).Where(l => l != null)],
        })],
    };

    private static void Forget()
    {
        _all = null;
        lock (Books) Books.Clear();
        Changed?.Invoke();
    }

    // ── 책 ─────────────────────────────────────────────────────

    /// <summary>그 퀘스트의 이야기 책 이름.</summary>
    public static string CacheOf(string uuid) => CachePrefix + uuid;

    /// <summary>퀘스트 책 이름인지.</summary>
    public static bool IsQuest(string cache) => cache.StartsWith(CachePrefix, StringComparison.Ordinal);

    /// <summary>모드를 켰으면 지어 둔 퀘스트 책 전부 — 전역 대본(StoryLog.GlobalBooks)에 얹는다.</summary>
    public static IEnumerable<string> ActiveBooks => On ? All.Where(q => q.Steps.Count > 0).Select(q => CacheOf(q.Uuid)) : [];

    /// <summary>그 책(구운 것). 없거나 못 구우면 null.</summary>
    public static DisevBook? Book(string cache)
    {
        lock (Books)
        {
            if (Books.TryGetValue(cache, out var had)) return had;
            var book = ByUuid(cache[CachePrefix.Length..]) is { } q ? Compile(q, out _) : null;
            Books[cache] = book;
            return book;
        }
    }

    /// <summary>그 책의 기한을 적어 두는 이야기 카운터 열쇠 — 세이브 꼴을 안 바꾸려고 카운터 표에 함께 든다.</summary>
    public static string DeadlineKey(string cache) => cache + "#기한";

    /// <summary>이 퀘스트가 지금 판에서 어디까지 왔는지.</summary>
    public enum State { NotStarted, InProgress, Done, Failed }

    /// <summary>지금 판에서의 형편과 지금 단계(진행 중일 때).</summary>
    public static (State State, int Step) StateOf(Quest q, Support.Local.Models.Player player)
    {
        string cache = CacheOf(q.Uuid);
        if (player.IsStoryArcClosed(cache)) return (State.Done, q.Steps.Count);
        int step = player.StoryStepOf(cache);
        if (step >= q.Steps.Count) return (State.Failed, step);
        return (step == 0 ? State.NotStarted : State.InProgress, step);
    }

    /// <summary>남은 기한(일). 기한이 없으면 null.</summary>
    public static int? DaysLeft(Quest q, Support.Local.Models.Player player) =>
        player.StoryProgress.TryGetValue(DeadlineKey(CacheOf(q.Uuid)), out int due)
            ? Math.Max(0, due - DayNumber(player.Date)) : null;

    /// <summary>날을 수 하나로 — 기한을 카운터 표(정수)에 적으려고.</summary>
    public static int DayNumber(DateTime date) => (int)(date - new DateTime(1400, 1, 1)).TotalDays;

    // ── 굽기 ───────────────────────────────────────────────────

    /// <summary>
    /// 퀘스트를 이야기 책으로 굽는다 — 단계마다 파트 하나. 못 구우면 null 이고 까닭을 <paramref name="error"/> 에 둔다.
    /// </summary>
    public static DisevBook? Compile(Quest q, out string error)
    {
        error = "";
        var parts = new List<DisevBook.Entry>();
        for (int i = 0; i < q.Steps.Count; i++)
        {
            var part = CompileStep(q, i);
            try
            {
                if (part.Deserialize<DisevBook.Entry>() is not { } entry) { error = $"{i + 1}단계를 못 읽었습니다"; return null; }
                parts.Add(entry);
            }
            catch (JsonException ex) { error = $"{i + 1}단계 — {ex.Message}"; return null; }
        }
        if (parts.Count == 0) { error = "단계가 없습니다"; return null; }
        var book = DisevBook.FromParts(parts, CacheOf(q.Uuid));
        if (book == null) error = DisevBook.LastError;
        return book;
    }

    /// <summary>단계 하나를 파트 하나로 — 기한 슬롯(있으면)과 본 슬롯.</summary>
    private static JsonObject CompileStep(Quest q, int index)
    {
        var step = q.Steps[index];
        bool last = index == q.Steps.Count - 1;
        var chunks = new JsonArray();
        var slots = new JsonArray();

        static JsonObject Op(string code, string call, JsonObject? args = null)
        {
            var o = new JsonObject { ["OpCode"] = code, ["Call"] = call };
            if (args != null) o["Args"] = args;
            return o;
        }
        static JsonObject End() => Op("FF", "End");
        JsonObject SetDeadline(int days) => Op("26 1C", "SetStat", new JsonObject
        {
            ["Stat"] = DeadlineStat, ["StatName"] = "퀘스트 남은 기한(일)", ["Value"] = new JsonObject { ["Const"] = Math.Max(0, days) },
        });
        // 실패 — 카운터를 단계 수로 건너뛴다. 책에 없는 파트라 더는 안 돈다(StateOf 가 「실패」로 읽는다).
        JsonObject Fail() => Op("58", "SkipSteps", new JsonObject { ["Skip"] = q.Steps.Count - index - 1 });

        // 기한 슬롯 — 앞 단계를 마친 날부터 센 기한이 다했으면 어느 사건에서든 실패로 보낸다.
        if (index > 0 && step.Days > 0)
        {
            chunks.Add(new JsonArray
            {
                Op("2D", "LessOrEqual", new JsonObject
                {
                    ["A"] = new JsonObject { ["Stat"] = DeadlineStat },
                    ["B"] = new JsonObject { ["Const"] = 0 },
                }),
                // 도시에 들거나 · 건물에 들거나 · 도시를 나설 때만(50 으로 묶는다) — 마을 사람 대사 사건에서 알리면 그 대사를 삼킨다.
                Op("7C", "EnteredCity"), Op("50", "Or"),
                Op("41 10", "NotInBuilding", new JsonObject { ["Building"] = 255 }), Op("50", "Or"),
                Op("5F", "LeftCityBySea"), Op("50", "Or"),
                Op("60", "LeftCityOnLand"),
                End(),
            });
            chunks.Add(new JsonArray
            {
                Say(step.FailText.Trim().Length > 0 ? step.FailText.Trim() : $"기한을 넘기고 말았다… 「{q.Title}」 퀘스트에 실패했다．", null),
                SetDeadline(0),
                Fail(),
                End(),
            });
            slots.Add(new JsonObject { ["Condition"] = chunks.Count - 2, ["Body"] = chunks.Count - 1 });
        }

        // 본 슬롯의 조건 — 장소 · 연도 · 무계약 · 아이템.
        var cond = new JsonArray();
        if (step.Trigger == "sea") cond.Add(Op("5F", "LeftCityBySea"));
        if (step.Trigger == "city") cond.Add(Op("7C", "EnteredCity"));
        // 건물 갈래인데 건물을 안 골랐으면 「아무 건물」 — 건물에 든 사건만 받는다(41 10 은 그 건물이 아니면 참이라 −1 로 견주면 늘 참).
        if (step.Trigger == "building" && step.Building < 0)
            cond.Add(Op("41 10", "NotInBuilding", new JsonObject { ["Building"] = 255 }));
        if (step.City >= 0) cond.Add(Op("17 08", "InCity", new JsonObject { ["City"] = step.City }));
        if (step.Trigger == "building" && step.Building >= 0)
            cond.Add(Op("17 10", "InBuilding", new JsonObject { ["Building"] = step.Building }));
        if (step.YearFrom > 0) cond.Add(Op("1B 16", "YearAtLeast", new JsonObject { ["Year"] = step.YearFrom }));
        if (step.YearTo > 0) cond.Add(Op("39 16", "YearAtMost", new JsonObject { ["Year"] = step.YearTo }));
        if (step.NoContract) cond.Add(Op("5A", "NoContract"));
        if (step.NeedItem.Trim().Length > 0 && UserItems.Resolve(step.NeedItem) is int need)
            cond.Add(Op("0F 05", "HasItem", new JsonObject { ["Item"] = need }));
        cond.Add(End());
        chunks.Add(cond);

        chunks.Add(Body(step.Lines, index, q, last, Op, End, SetDeadline, Fail));
        slots.Add(new JsonObject { ["Condition"] = chunks.Count - 2, ["Body"] = chunks.Count - 1 });

        return new JsonObject { ["Index"] = index, ["Step"] = index, ["Slots"] = slots, ["Chunks"] = chunks };
    }

    /// <summary>
    /// 몸통 — 「[아니오]」 · 「[놓쳤을 때]」 앞까지가 이 단계를 마치는 길이고, 마치면 다음 단계의 기한을 걸고 넘어간다
    /// (마지막 단계면 책을 닫는다). 표지 아래는 거절했거나 졌을 때의 갈래 — 단계에 머문다(「[실패]」를 두면 실패).
    /// </summary>
    private static JsonArray Body(List<UserDiscoveries.SceneLine> lines, int index, Quest q, bool last,
                                  Func<string, string, JsonObject?, JsonObject> op, Func<JsonObject> end,
                                  Func<int, JsonObject> setDeadline, Func<JsonObject> fail)
    {
        var body = new JsonArray();
        var pending = new List<(string Marker, string Label)>();   // 아직 갈래를 못 단 물음 · 싸움
        int labels = 0;
        bool success = true;   // 아직 마치는 길에 있는지

        void Finish()
        {
            int next = last ? 0 : q.Steps[index + 1].Days;
            body.Add(setDeadline(next));
            if (last) body.Add(op("04", "CloseStory", null));
            else body.Add(op("06", "AdvanceStep", null));
            body.Add(end());
        }

        foreach (var line in lines)
        {
            switch (line.Kind)
            {
                case "no" or "lose":
                {
                    string marker = line.Kind == "no" ? "ask" : "fight";
                    int at = pending.FindIndex(p => p.Marker == marker);
                    if (at < 0) continue;   // 짝 없는 표지는 건너뛴다
                    if (success) { Finish(); success = false; }
                    else body.Add(end());   // 앞 갈래를 닫는다 — 단계에 머문다
                    var (_, label) = pending[at];
                    pending.RemoveAt(at);
                    body.Add(new JsonObject { ["Label"] = label, ["OpCode"] = "46", ["Call"] = "ClearResult" });
                    continue;
                }
                case "ask":
                {
                    // 물음도 대사와 같은 꼴(화자 · 초상화)이다 — 명령만 0B 0A 로.
                    var ask = UserDiscoveries.SayLine(line.Text, line.Speaker, line.Face);
                    ask["OpCode"] = "0B 0A";
                    ask["Call"] = "AskYesNo";
                    body.Add(ask);
                    string label = $"L{++labels}";
                    body.Add(new JsonObject { ["OpCode"] = "43 45", ["GotoIf"] = new JsonObject { ["Call"] = "ResultFalse" }, ["Target"] = label });
                    pending.Add(("ask", label));
                    continue;
                }
                case "battle" or "land" or "duel":
                {
                    Fight(body, line, op, q.Fleets);
                    string label = $"L{++labels}";
                    body.Add(new JsonObject { ["OpCode"] = "43 45", ["GotoIf"] = new JsonObject { ["Call"] = "ResultFalse" }, ["Target"] = label });
                    pending.Add(("fight", label));
                    continue;
                }
                case "fail":
                    if (line.Text.Trim().Length > 0) body.Add(Say(line.Text.Trim(), null));
                    body.Add(setDeadline(0));
                    body.Add(fail());
                    body.Add(end());
                    if (success) success = false;   // 마치는 길이 여기서 끊겼다 — 뒤에 마칠 길이 없다
                    continue;
            }
            Emit(body, line, op);
        }
        if (success) Finish();
        else body.Add(end());
        // 갈래를 못 단 물음 · 싸움 — 거절하거나 지면 아무 말 없이 단계에 머문다.
        foreach (var (_, label) in pending)
        {
            body.Add(new JsonObject { ["Label"] = label, ["OpCode"] = "46", ["Call"] = "ClearResult" });
            body.Add(end());
        }
        return body;
    }

    private static JsonObject Say(string text, string? speaker, string? face = null) => UserDiscoveries.SayLine(text, speaker, face);

    /// <summary>「+1000」 · 「-500」 · 「300」 따위를 수로. 못 읽으면 null.</summary>
    public static int? Amount(string text)
    {
        string s = text.Replace(",", "").Replace("닢", "").Trim();
        return int.TryParse(s, out int n) ? n : null;
    }

    /// <summary>대사 · 일 한 줄.</summary>
    private static void Emit(JsonArray body, UserDiscoveries.SceneLine line, Func<string, string, JsonObject?, JsonObject> op)
    {
        switch (line.Kind)
        {
            case "say" when line.Text.Length > 0:
                body.Add(Say(line.Text, line.Speaker, line.Face));
                break;
            case "gold" when Amount(line.Text) is int gold and not 0:
                body.Add(op(gold > 0 ? "19 14" : "1A 14", gold > 0 ? "AddGold" : "SubGold", new JsonObject { ["Amount"] = Math.Abs(gold) }));
                break;
            case "fame" when Amount(line.Text) is int fame and not 0:
                body.Add(op(fame > 0 ? "19 1C" : "1A 1C", fame > 0 ? "AddStat" : "SubStat", new JsonObject
                {
                    ["Stat"] = 17, ["StatName"] = "명성", ["Value"] = new JsonObject { ["Const"] = Math.Abs(fame) },
                }));
                break;
            case "item" when UserItems.Resolve(line.Text) is int item:
                body.Add(op("00 05", "GiveItem", new JsonObject { ["Item"] = item }));
                break;
            case "take" when UserItems.Resolve(line.Text) is int lost:
                body.Add(op("57 05", "RemoveItem", new JsonObject { ["Item"] = lost }));
                break;
            case "gameover":
                body.Add(op("4A", "GameOver", null));
                break;
            case "sound" when UserDiscoveries.SoundPart(line.Text) is int part:
                body.Add(op("0E 03", "PlaySound", new JsonObject { ["Id"] = part + WaveBank.FirstSoundId }));
                break;
            case "days" when UserDiscoveries.DaysRange(line.Text) is var (from, to):
                body.Add(op("32", "AdvanceDays", new JsonObject
                {
                    ["Days"] = to > from
                        ? new JsonObject { ["Random"] = new JsonObject { ["From"] = from, ["Width"] = to - from + 1 } }
                        : new JsonObject { ["Const"] = from },
                }));
                break;
        }
    }

    /// <summary>싸움 한 줄 — 해전이면 적 함대와 0D 0D(SeaTerms), 일기토면 0C 0D(DuelTerms), 육상전이면 그림 벌 · 병력을 맞춘 뒤 2F 0D 인물(커스텀 발견물과 같다).</summary>
    private static void Fight(JsonArray body, UserDiscoveries.SceneLine line, Func<string, string, JsonObject?, JsonObject> op,
                              IReadOnlyList<Support.Local.Models.Fleet>? fleets)
    {
        if (line.Kind == "duel")
        {
            foreach (var duel in DuelTerms.Bake(line.Text)) body.Add(duel);
            return;
        }
        if (line.Kind == "battle")
        {
            foreach (var fight in SeaTerms.Bake(line.Text, fleets)) body.Add(fight);
            return;
        }
        var t = UserDiscoveries.LandTerms(line.Text);
        if (t.DuelSet >= 0) body.Add(op("26 0F", "SetDuelSet", new JsonObject { ["Set"] = t.DuelSet }));
        if (t.Ours >= 0)
            body.Add(op("26 1C", "SetStat", new JsonObject { ["Stat"] = 2, ["Value"] = new JsonObject { ["Const"] = t.Ours } }));
        if (t.FoeFrom >= 0)
            body.Add(op("26 1C", "SetStat", new JsonObject
            {
                ["Stat"] = 16,
                ["Value"] = t.FoeTo > t.FoeFrom
                    ? new JsonObject { ["Random"] = new JsonObject { ["From"] = t.FoeFrom, ["Width"] = t.FoeTo - t.FoeFrom + 1 } }
                    : new JsonObject { ["Const"] = t.FoeFrom },
            }));
        body.Add(op("2F 0D", "LandBattle", new JsonObject { ["Person"] = Math.Max(0, t.Person) }));
    }

    // ── 짓기 · 고치기 · 지우기 ─────────────────────────────────

    /// <summary>빈 단계 하나.</summary>
    public static Step BlankStep(int city = -1) =>
        new("새 단계", "building", city, 4, 0, 0, false, "", 0, "", [new("say", "부관", "제독， 무슨 일이 있는 것 같습니다．")]);

    /// <summary>빈 퀘스트 하나 — 새 UUID 를 받는다.</summary>
    public static Quest Blank(string author = "") =>
        new(Guid.NewGuid().ToString(), "새 퀘스트", "", [BlankStep()], author);

    /// <summary>
    /// 예제 — 리스본 술집에서 의뢰를 받아 30일 안에 런던 교역소에 편지를 전하는 두 단계. 지은 것이 하나도 없을 때 보인다.
    /// </summary>
    public static Quest Example { get; } = new(
        "00000000-0000-4000-8000-000000000007", "(예제) 런던으로 가는 편지",
        "리스본 술집의 상인이 런던 교역소에 급한 편지를 전해 달라고 한다. 30일 안에 닿아야 한다.",
        [
            new("리스본 술집에서 상인의 부탁을 듣는다", "building", 0, 4, 0, 0, false, "", 0, "",
            [
                new("say", "술집", "제독， 저기 상인 한 분이 급한 부탁이 있다는군요．"),
                new("ask", "", "런던 교역소에 편지를 전해 주시겠소？ 30일 안에 닿아야 하오．"),
                new("say", "", "편지를 받았다．"),
                new("gold", null, "+5000"),
                new("no"),
                new("say", "", "상인은 실망한 얼굴로 돌아섰다．"),
            ]),
            new("30일 안에 런던 교역소에 편지를 전한다", "building", 38, 1, 0, 0, false, "", 30, "편지를 제때 전하지 못했다… 상인의 신용을 잃었다．",
            [
                new("say", "교역소", "리스본에서 온 편지라고？ 이렇게 빨리 오다니， 고맙소！"),
                new("gold", null, "+20000"),
                new("fame", null, "+100"),
            ]),
        ]);

    /// <summary>적는다. 잘 됐으면 null, 아니면 까닭.</summary>
    public static string? Save(Quest q)
    {
        try
        {
            string dir = Path.Combine(Folder, q.Uuid);
            Directory.CreateDirectory(dir);
            q = q with { Fleets = SeaTerms.Embed(q.Steps.SelectMany(s => s.Lines), q.Fleets) };
            File.WriteAllText(Path.Combine(dir, EntryFile), JsonSerializer.Serialize(q with { Version = FormatVersion }, Pretty));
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

    /// <summary>장면이 쓰는 사람이 지은 아이템(UUID) — 내보낼 때 함께 담는다.</summary>
    public static IEnumerable<string> ItemRefs(Quest q) =>
        q.Steps.SelectMany(s => s.Lines.Where(l => l.Kind is "item" or "take").Select(l => l.Text.Trim())
                                       .Append(s.NeedItem.Trim()))
               .Where(t => Guid.TryParse(t, out _)).Distinct();

    /// <summary>알맹이 셈 — 공유한 뒤 고쳤는지 볼 때.</summary>
    public static string ContentHash(Quest q) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(q with { Version = FormatVersion }))))[..16];

    /// <summary>내보낸다(<c>.cdsquest</c> — zip 에 quest.json 과 쓰는 아이템). 잘 됐으면 null, 아니면 까닭.</summary>
    public static string? Export(string uuid, string path)
    {
        if (ByUuid(uuid) is not { } q) return "그 퀘스트가 없습니다";
        try
        {
            if (File.Exists(path)) File.Delete(path);
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            zip.CreateEntryFromFile(Path.Combine(Folder, uuid, EntryFile), EntryFile);
            foreach (string item in ItemRefs(q)) UserItems.WriteTo(zip, item);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { return ex.Message; }
    }

    /// <summary>
    /// 불러온다 — 같은 UUID 가 있으면 <paramref name="overwrite"/> 로 물어 덮는다. 파일에 든 아이템도 들인다.
    /// </summary>
    public static (Quest? Quest, string Message) Import(string path, Func<Quest, Quest, bool> overwrite,
                                                        Func<UserItems.Entry, UserItems.Entry, bool>? overwriteItem = null)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            if (zip.GetEntry(EntryFile) is not { } head) return (null, "퀘스트 파일이 아닙니다(quest.json 이 없습니다).");
            Quest? q;
            using (var stream = head.Open()) q = JsonSerializer.Deserialize<Quest>(stream);
            if (q is not { Uuid.Length: > 0 } || !Guid.TryParse(q.Uuid, out _)) return (null, "quest.json 을 읽지 못했습니다.");
            if (q.Version > FormatVersion) return (null, "더 새 버전의 게임에서 만든 퀘스트입니다. 게임을 업데이트해 주세요.");
            q = Normalized(q);
            if (ByUuid(q.Uuid) is { } had && !overwrite(had, q)) return (null, "불러오지 않았습니다.");

            var items = UserItems.ImportFrom(zip, overwriteItem);
            string dir = Path.Combine(Folder, q.Uuid);
            Directory.CreateDirectory(dir);
            head.ExtractToFile(Path.Combine(dir, EntryFile), overwrite: true);
            Forget();
            var message = new List<string> { $"「{q.Title}」 을 불러왔습니다 — {q.Steps.Count}단계." };
            var got = items.Added.Concat(items.Replaced).ToList();
            if (got.Count > 0) message.Add($"아이템도 불러왔습니다 — {string.Join(" · ", got.Select(i => $"{i.Entry.Name}({i.Id}번)"))}.");
            return (q, string.Join("\n", message));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                                      or JsonException or NotSupportedException)
        {
            return (null, $"불러오지 못했습니다 — {ex.Message}");
        }
    }
}
