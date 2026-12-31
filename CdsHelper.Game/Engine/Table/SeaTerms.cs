using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CdsHelper.Game.Engine.Sea;
using CdsHelper.Support.Local.Models;

namespace CdsHelper.Game.Local.Helpers;

/// <summary>
/// 장면의 「[해전]」 줄 — 글을 풀고, 발견 대본 명령으로 굽는다. 커스텀 발견물과 추가 퀘스트가 함께 쓴다.
/// </summary>
/// <remarks>
/// <code>
///   [해전] 크라켄                                  바다 괴물(함대 · 제독 · 배가 없다)
///   [해전] 터키 해군                               함대(FleetTable) — 그 함대의 제독과 배
///   [해전] 터키 해군 제독 우르그백                  배는 터키 해군 것, 제독은 우르그백(이름 · 얼굴 · 능력)
///   [해전] 터키 해군 제독 우르그백 배 갤리온,다우x2  배까지 — 첫 척이 기함
///   [해전] 우르그백                                인물 — 그 사람의 나라와 능력으로 짓는다
/// </code>
/// 굽는 꼴은 <c>7D 00 [나라]</c> · <c>7D 06 [배]</c>… · <c>0D 0D [제독]</c> 이다.
/// </remarks>
public static class SeaTerms
{
    /// <summary>푼 줄. 못 풀었으면 <see cref="Error"/> 에 까닭이 있다.</summary>
    /// <param name="Person">싸울 인물(괴물이면 괴물 번호). 못 찾았으면 −1.</param>
    /// <param name="Nation">배를 짓는 나라. −1 이면 그 인물의 나라다.</param>
    /// <param name="Ships">정한 배들. 비었으면 저절로 짓는다.</param>
    /// <param name="Fleet">줄이 가리킨 함대. 괴물 · 인물이면 null.</param>
    /// <param name="AdmiralText">「제독」 뒤의 글. 없으면 빈 글.</param>
    /// <param name="ShipsText">「배」 뒤의 글. 없으면 빈 글.</param>
    public sealed record Terms(int Person, int Nation, IReadOnlyList<FleetShip> Ships, Fleet? Fleet,
                               string AdmiralText, string ShipsText, string? Error)
    {
        /// <summary>바다 괴물인지.</summary>
        public bool Monster => IsMonster(Person);
    }

    private static readonly Regex Line = new(@"^(?<who>.+?)(?:\s+제독\s+(?<adm>.+?))?(?:\s+배\s+(?<ships>.+))?$");
    private static readonly Regex Hulls = new(@"^(?<name>.+?)(?:\s*[xX×*]\s*(?<n>\d+))?$");

    /// <summary>바다 괴물 번호인지.</summary>
    public static bool IsMonster(int person) => person is >= EnemyFleet.FirstMonster and <= EnemyFleet.LastMonster;

    /// <summary>줄을 푼다.</summary>
    /// <param name="embedded">발견물 · 퀘스트에 함께 담긴 함대. 이 PC 에 없는 함대를 여기서 찾는다.</param>
    public static Terms Parse(string text, IReadOnlyList<Fleet>? embedded = null)
    {
        static Terms Fail(string why) => new(-1, -1, [], null, "", "", why);

        var m = Line.Match(text.Trim());
        if (!m.Success) return Fail("상대를 적어 주세요");
        string who = m.Groups["who"].Value.Trim(), admiral = m.Groups["adm"].Value.Trim(), shipsText = m.Groups["ships"].Value.Trim();

        if (UserDiscoveries.Monsters.FirstOrDefault(x => x.Name == who) is { Name: not null } monster)
            return admiral.Length + shipsText.Length > 0
                ? Fail("바다 괴물에는 제독이나 배를 정할 수 없습니다")
                : new Terms(monster.Person, -1, [], null, "", "", null);

        var fleet = Find(who, embedded);
        int person = fleet?.Admiral ?? PersonOf(who);
        if (fleet == null && person < 0) return Fail($"「{who}」 — 그런 함대 · 괴물 · 인물이 없습니다");
        if (admiral.Length > 0 && (person = PersonOf(admiral)) < 0) return Fail($"제독 「{admiral}」 — 그런 인물이 없습니다");
        if (IsMonster(person)) return Fail("바다 괴물은 제독이 될 수 없습니다");

        IReadOnlyList<FleetShip> ships = fleet?.Ships ?? [];
        if (shipsText.Length > 0)
        {
            if (ShipsOf(shipsText, out string why) is not { } picked) return Fail(why);
            ships = picked;
        }
        return new Terms(person, fleet?.Nation ?? -1, ships, fleet, admiral, shipsText, null);
    }

    /// <summary>고를 수 있는 인물 — 원본 표 뒤에 더한 인물(<see cref="AddedPersons"/>)을 붙인다. 이름 없는 줄과 바다 괴물은 뺀다.</summary>
    public static IEnumerable<PersonTable.Row> People() =>
        PersonTable.Open().People.Concat(AddedPersons.All.Select((e, i) => AddedPersons.RowOf(e, AddedPersons.FirstId + i)))
                   .Where(p => p.Name.Length > 0 && !IsMonster(p.Id)).DistinctBy(p => p.Id);

    /// <summary>인물 이름(가운뎃점은 빼도 된다)이나 번호를 번호로. 없으면 −1.</summary>
    public static int PersonOf(string who)
    {
        var table = PersonTable.Open();
        if ((int.TryParse(who, out int id) ? table.Find(id) : table.FindByName(who)) is { } row) return row.Id;
        // 표의 이름은 「우르그·백」처럼 가운뎃점이 든다 — 손으로 적은 「우르그백」 · 「우르그 백」도 받는다.
        static string Bare(string name) => name.Replace("·", "").Replace(" ", "");
        string bare = Bare(who);
        return bare.Length == 0 ? -1 : People().FirstOrDefault(p => Bare(p.Name) == bare)?.Id ?? -1;
    }

    /// <summary>「갤리온,다우x2」를 배들로. 못 풀면 null 이고 까닭은 <paramref name="error"/>.</summary>
    private static List<FleetShip>? ShipsOf(string text, out string error)
    {
        error = "";
        var ships = new List<FleetShip>();
        foreach (string piece in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var m = Hulls.Match(piece);
            string name = m.Groups["name"].Value;
            // 줄에는 앱에 실린 선박만 쓴다 — 내가 만든 선박은 받은 분에게 없으니 함대에 담아 보낸다.
            // 「갤리온」처럼 선체 이름만 적으면 그 선체의 기본 배다.
            var ship = ShipTable.Base.FirstOrDefault(s => s.Name == name || s.Id == name)?.Ship
                       ?? (Hull.Rows.FirstOrDefault(r => r.Name == name || r.Key == name) is { } hull ? ShipTable.Stock(hull.Id) : null);
            if (ship == null)
            {
                error = ShipTable.FindByName(name) != null ? $"「{name}」 — 내가 만든 선박은 함대에 넣어서 써 주세요"
                    : $"배 「{name}」 — 그런 선박이 없습니다. 「갤리온」이나 「전투용 코구」처럼 적어 주세요";
                return null;
            }
            int count = 1;
            if (m.Groups["n"].Success && (!int.TryParse(m.Groups["n"].Value, out count) || count < 1)
                || ships.Count + count > Fleet.MaxShips)
            {
                error = $"배는 1~{Fleet.MaxShips}척까지입니다";
                return null;
            }
            for (int i = 0; i < count; i++) ships.Add(ship);
        }
        if (ships.Count > 0) return ships;
        error = "배를 적어 주세요";
        return null;
    }

    /// <summary>줄의 글을 짓는다 — 빈 칸은 안 적는다.</summary>
    public static string Write(string who, string admiral = "", IReadOnlyList<string>? ships = null)
    {
        string text = who.Trim();
        if (admiral.Trim().Length > 0) text += $" 제독 {admiral.Trim()}";
        if (ships is { Count: > 0 }) text += $" 배 {string.Join(",", ships)}";
        return text;
    }

    // ── 함께 담는 함대 ──────────────────────────────────────────

    /// <summary>
    /// 이름의 함대 — 앱에 실린 것, 내 함대, 담긴 함대 차례다. 담긴 것과 이름만 같고 Key 가 다른 내 함대가 있으면 담긴 것을 쓴다
    /// (받은 발견물이 내 함대 때문에 달라지지 않게).
    /// </summary>
    private static Fleet? Find(string name, IReadOnlyList<Fleet>? embedded)
    {
        var here = FleetTable.FindByName(name);
        if (here != null && FleetTable.IsBase(here)) return here;
        var packed = embedded?.FirstOrDefault(f => f?.Name == name);
        return here != null && (packed == null || packed.Key == here.Key) ? here : packed;
    }

    /// <summary>그 줄들이 쓰는 사람이 지은 함대 — 발견물 · 퀘스트에 함께 담는다. 하나도 없으면 null.</summary>
    public static List<Fleet>? Embed(IEnumerable<UserDiscoveries.SceneLine> lines, IReadOnlyList<Fleet>? embedded)
    {
        var used = lines.Where(l => l.Kind == "battle").Select(l => Parse(l.Text, embedded).Fleet)
                        .OfType<Fleet>().Where(f => !FleetTable.IsBase(f)).DistinctBy(f => f.Key).ToList();
        return used.Count > 0 ? used : null;
    }

    /// <summary>괴물이 아닌 상대와의 해전이 있는지 — 이런 장면은 예전 판이 크라켄으로 잘못 읽는다.</summary>
    public static bool AnyFleet(IEnumerable<UserDiscoveries.SceneLine>? lines) =>
        (lines ?? []).Any(l => l.Kind == "battle" && UserDiscoveries.Monsters.All(m => m.Name != l.Text.Trim()));

    // ── 굽기 ───────────────────────────────────────────────────

    /// <summary>수 칸에서 「저절로」 · 「대포 없음」.</summary>
    private const int Auto = 0xFFFF, NoGun = 0xFFFE;

    /// <summary>줄 하나를 대본 명령으로. 못 푼 줄은 예전처럼 크라켄이다(저장할 때 막으므로 손으로 고친 파일에서만 생긴다).</summary>
    public static IEnumerable<JsonObject> Bake(string text, IReadOnlyList<Fleet>? embedded)
    {
        static JsonObject Op(string code, string call, JsonObject args) => new() { ["OpCode"] = code, ["Call"] = call, ["Args"] = args };

        var t = Parse(text, embedded);
        if (t.Error == null && !t.Monster)
        {
            if (t.Nation >= 0) yield return Op("7D 00", "SetSeaFleet", new JsonObject { ["Nation"] = t.Nation });
            foreach (var s in t.Ships.Where(s => s.HullId >= 0).Take(Fleet.MaxShips))
                yield return Op("7D 06", "AddFleetShip", new JsonObject
                {
                    ["Hull"] = s.HullId,
                    ["Hp"] = Number(s.Hp), ["Speed"] = Number(s.Speed), ["Capacity"] = Number(s.Capacity),
                    ["Sails"] = s.Sails is { } sails ? sails.Take(Ship.MastSlots).Select((v, i) => (v & 3) << (i * 2)).Sum() : Auto,
                    ["Gun"] = s.Gun is < 0 ? NoGun : Number(s.Gun),
                    ["Guns"] = Number(s.Guns), ["Crew"] = Number(s.Crew), ["Figurehead"] = Number(s.Figurehead),
                });
        }
        yield return Op("0D 0D", "SeaBattle", new JsonObject { ["Person"] = t.Error == null ? t.Person : EnemyFleet.Kraken });
    }

    private static int Number(int? value) => value is { } v ? Math.Clamp(v, 0, NoGun - 1) : Auto;

    /// <summary>대본 명령 <c>7D 06</c> 의 칸들을 배로 되돌린다. 모르는 선체면 null.</summary>
    public static FleetShip? ShipOf(Func<string, int> arg)
    {
        int hull = arg("Hull");
        if (hull < 0 || hull >= Hull.Rows.Length) return null;
        int? Get(string key) => arg(key) is var v && v != Auto ? v : null;
        return new FleetShip(Hull.Rows[hull].Key, Get("Hp"), Get("Speed"), Get("Capacity"),
                             Get("Sails") is { } bits ? [bits & 3, (bits >> 2) & 3, (bits >> 4) & 3] : null,
                             Get("Gun") is { } gun ? (gun == NoGun ? -1 : gun) : null,
                             Get("Guns"), Get("Crew"), Get("Figurehead"));
    }
}
