using System.IO;
using System.Text.Json;
using CdsHelper.Support.Local.Helpers;
using CdsHelper.Support.Local.Models;

namespace CdsHelper.Game.Local.Helpers;

/// <summary>
/// 선박 표 — 앱에 실린 선박(<c>exe-tables/ships.json</c>)과 내가 만든 선박(<c>%APPDATA%\CdsHelper\ships.json</c>).
/// </summary>
/// <remarks>
/// 앱에 실린 것은 선체마다 대포별 넷(순찰용 세이커 · 전투용 캘버린 · 돌격용 페리에 · 포격용 캐논)과 강화한 배들이다.
/// 선박에는 빈 칸이 없다 — 안 적힌 칸은 읽을 때 기본값(<see cref="Fill"/>)으로 채운다. 원본 적 함대의 편성(<see cref="Engine.Sea.EnemyFleet.LineupsOf"/>)은 대포별 선박으로 이루어진다.
/// </remarks>
public static class ShipTable
{
    private const string TableName = "선박표", UserFile = "ships.json";

    /// <summary>파일의 알맹이.</summary>
    public sealed record Snapshot(List<ShipDesign> Ships);

    private static readonly JsonSerializerOptions Pretty = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>대포 갈래 0~3 의 id 끝말.</summary>
    private static readonly string[] GunKeys = ["saker", "culverin", "perrier", "cannon"], GunWords = ["순찰용", "전투용", "돌격용", "포격용"];

    private static IReadOnlyList<ShipDesign>? _base;
    private static List<ShipDesign>? _mine;
    private static Dictionary<string, ShipDesign>? _byId;

    /// <summary>내 선박 파일이 깨져 못 읽은 까닭. 이때는 덮어쓰지 않는다. 멀쩡하면 null.</summary>
    public static string? Broken { get; private set; }

    /// <summary>앱에 실린 선박. 표를 못 읽으면 선체마다 대포별 넷이다.</summary>
    public static IReadOnlyList<ShipDesign> Base =>
        _base ??= TableCache.ReadBase<Snapshot>(TableName)?.Data?.Ships is { Count: > 0 } rows
            ? [.. Clean(rows)] : [.. from hull in Hull.Rows
                    from gun in Enumerable.Range(0, GunKeys.Length)
                    select new ShipDesign(IdOf(hull.Id, gun), $"{GunWords[gun]} {hull.Name}", Fill(new FleetShip(hull.Key, Gun: gun)))];

    /// <summary>
    /// 빈 칸을 기본값으로 채운다 — 내구 · 추진력 · 용량 · 돛은 선체 값, 대포는 세이커포다.
    /// 문수와 승원은 원본의 보통 해적(무력 55 · 지력 45)이 이끌 때의 값이다.
    /// </summary>
    public static FleetShip Fill(FleetShip ship)
    {
        if (ship.HullId is not (>= 0 and var id)) return ship;
        var spec = Hull.Table[id];
        return ship with
        {
            Hp = ship.Hp ?? spec.Hp, Speed = ship.Speed ?? spec.Speed, Capacity = ship.Capacity ?? spec.Capacity,
            Sails = ship.Sails ?? [.. spec.Sails], Gun = ship.Gun ?? 0,
            Guns = ship.Guns ?? Math.Min((spec.GunsMin + 2) * 102 / 200 + 1, spec.GunsMax),
            Crew = ship.Crew ?? Math.Min(spec.Crew + 46, FleetShip.CrewLimit * spec.Crew),
        };
    }

    /// <summary>그 선체의 기본 배 — 순찰용(세이커포)이다.</summary>
    public static FleetShip Stock(int hull) => Find(IdOf(hull, 0))?.Ship ?? Fill(FleetShip.Of(hull));

    /// <summary>내가 만든 선박.</summary>
    public static IReadOnlyList<ShipDesign> Mine => _mine ??= ReadMine();

    /// <summary>모든 선박 — 앱에 실린 것이 앞이다.</summary>
    public static IEnumerable<ShipDesign> All => Base.Concat(Mine);

    /// <summary>앱에 실린 선박인지.</summary>
    public static bool IsBase(ShipDesign ship) => Base.Any(s => s.Id == ship.Id);

    /// <summary>id 로 찾는다. 없으면 null.</summary>
    public static ShipDesign? Find(string? id) =>
        id == null ? null : (_byId ??= All.DistinctBy(s => s.Id).ToDictionary(s => s.Id)).GetValueOrDefault(id);

    /// <summary>이름으로 찾는다. 없으면 null.</summary>
    public static ShipDesign? FindByName(string name) => All.FirstOrDefault(s => s.Name == name.Trim());

    /// <summary>그 선체에 그 대포를 실은 선박의 id.</summary>
    public static string IdOf(int hull, int gun) => $"{Hull.Rows[hull].Key}-{GunKeys[Math.Clamp(gun, 0, GunKeys.Length - 1)]}";

    /// <summary>함대의 배를 지금 선박 표의 값으로 맞춘다. 표에 없는 선박이면 담겨 있는 값을 그대로 쓴다.</summary>
    public static FleetShip Resolve(FleetShip ship) =>
        Find(ship.ShipId)?.Ship ?? (!ship.Customized && ship.HullId >= 0 ? Stock(ship.HullId) : ship);

    /// <summary>함대에 든 배의 이름 — 선박 이름, 없으면 선체 이름.</summary>
    public static string NameOf(FleetShip ship) => Find(ship.ShipId)?.Name ?? ship.HullName;

    private static string UserPath => UserDataFolder.Combine(UserFile);

    private static IEnumerable<ShipDesign> Clean(IEnumerable<ShipDesign?> rows) =>
        rows.OfType<ShipDesign>().Where(s => !string.IsNullOrWhiteSpace(s.Id) && !string.IsNullOrWhiteSpace(s.Name) && s.Spec is { HullId: >= 0 })
            .Select(s => s with { Spec = Fill(s.Spec) });

    private static List<ShipDesign> ReadMine()
    {
        Broken = null;
        try
        {
            if (!File.Exists(UserPath)) return [];
            var rows = JsonSerializer.Deserialize<TableCache.Cached<Snapshot>>(File.ReadAllText(UserPath))?.Data?.Ships;
            if (rows != null) return [.. Clean(rows)];
            Broken = "알맹이(Data.Ships)가 없습니다";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { Broken = ex.Message; }
        return [];
    }

    /// <summary>내 선박을 더하거나(새 id) 고친다. 잘 됐으면 null, 아니면 까닭.</summary>
    public static string? Save(ShipDesign ship)
    {
        string name = ship.Name.Trim();
        if (name.Length == 0) return "선박 이름이 비었습니다";
        if (name != ship.Name || name.Contains('\n') || name.Contains(',')) return "선박 이름에서 앞뒤의 빈칸과 쉼표를 빼 주세요";
        if (All.Any(s => s.Id != ship.Id && s.Name == name)) return $"「{name}」 선박이 이미 있습니다";
        var rows = Mine.ToList();
        int at = rows.FindIndex(s => s.Id == ship.Id);
        if (at >= 0) rows[at] = ship; else rows.Add(ship);
        return Write(rows);
    }

    /// <summary>내 선박을 지운다. 내 함대가 쓰고 있으면 지우지 않는다.</summary>
    public static string? Delete(string id)
    {
        var users = FleetTable.Mine.Where(f => f.Ships?.Any(s => s.ShipId == id) == true).Select(f => $"「{f.Name}」").ToList();
        return users.Count > 0 ? $"{string.Join(" · ", users)} 함대가 쓰고 있습니다. 함대에서 먼저 빼 주세요" : Write([.. Mine.Where(s => s.Id != id)]);
    }

    private static string? Write(List<ShipDesign> rows)
    {
        if (Broken is { } broken) return $"내 선박 파일이 깨져 있어 덮어쓰지 않았습니다({UserPath}) — {broken}";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(UserPath)!);
            string part = UserPath + ".part";
            File.WriteAllText(part, JsonSerializer.Serialize(new TableCache.Cached<Snapshot>("", new Snapshot(rows), "내 선박"), Pretty));
            File.Move(part, UserPath, overwrite: true);
            _mine = rows;
            _byId = null;
            // 함대는 선박 값을 물고 있으니 다음에 볼 때 새 값으로 다시 맞춘다.
            FleetTable.Forget();
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ex.Message; }
    }
}
