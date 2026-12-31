using System.IO;
using System.Text.Json;
using CdsHelper.Support.Local.Helpers;
using CdsHelper.Support.Local.Models;

namespace CdsHelper.Game.Local.Helpers;

/// <summary>
/// 함대 표 — 앱에 실린 함대(<c>exe-tables/fleets.json</c>)와 사람이 지은 함대(<c>%APPDATA%\CdsHelper\fleets.json</c>).
/// </summary>
/// <remarks>
/// 앱에 실린 것은 조우 인물 아홉(262~270)이고 고치지 않는다 — 베껴서 내 함대로 고친다. 내 함대는 사용자 폴더에 두어
/// 업데이트해도 남고, 커스텀 발견물 · 추가 퀘스트가 쓰면 그 파일에 함께 담긴다(<see cref="SeaTerms.Embed"/>).
/// </remarks>
public static class FleetTable
{
    private const string TableName = "함대표", UserFile = "fleets.json";

    /// <summary>파일의 알맹이.</summary>
    public sealed record Snapshot(List<Fleet> Fleets);

    private static readonly JsonSerializerOptions Pretty = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private static IReadOnlyList<Fleet>? _base;
    private static List<Fleet>? _mine;

    /// <summary>내 함대 파일이 깨져 못 읽은 까닭. 이때는 덮어쓰지 않는다. 멀쩡하면 null.</summary>
    public static string? Broken { get; private set; }

    /// <summary>앱에 실린 함대.</summary>
    public static IReadOnlyList<Fleet> Base =>
        _base ??= TableCache.ReadBase<Snapshot>(TableName)?.Data?.Fleets is { Count: > 0 } rows
            ? [.. Clean(rows)] : Engine.Sea.Encounter.BuiltinFleets;

    /// <summary>내가 지은 함대.</summary>
    public static IReadOnlyList<Fleet> Mine => _mine ??= ReadMine();

    /// <summary>모든 함대 — 앱에 실린 것이 앞이다.</summary>
    public static IEnumerable<Fleet> All => Base.Concat(Mine);

    /// <summary>앱에 실린 함대인지.</summary>
    public static bool IsBase(Fleet fleet) => Base.Any(f => f.Key == fleet.Key);

    /// <summary>이름으로 찾는다. 없으면 null.</summary>
    public static Fleet? FindByName(string name) => All.FirstOrDefault(f => f.Name == name.Trim());

    private static string UserPath => UserDataFolder.Combine(UserFile);

    private static IEnumerable<Fleet> Clean(IEnumerable<Fleet?> rows) =>
        rows.OfType<Fleet>().Where(f => !string.IsNullOrWhiteSpace(f.Key) && !string.IsNullOrWhiteSpace(f.Name))
            .Select(f => f.Ships is { Count: > 0 } ships ? f with { Ships = [.. ships.OfType<FleetShip>().Select(ShipTable.Resolve)] } : f);

    /// <summary>읽어 둔 함대를 잊는다 — 선박 표(<see cref="ShipTable"/>)가 바뀌면 배를 다시 맞춰야 한다.</summary>
    internal static void Forget() => (_base, _mine) = (null, null);

    private static List<Fleet> ReadMine()
    {
        Broken = null;
        try
        {
            if (!File.Exists(UserPath)) return [];
            var rows = JsonSerializer.Deserialize<TableCache.Cached<Snapshot>>(File.ReadAllText(UserPath))?.Data?.Fleets;
            if (rows != null) return [.. Clean(rows)];
            Broken = "알맹이(Data.Fleets)가 없습니다";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { Broken = ex.Message; }
        return [];
    }

    /// <summary>내 함대를 더하거나(새 Key) 고친다. 잘 됐으면 null, 아니면 까닭.</summary>
    public static string? Save(Fleet fleet)
    {
        if (NameTrouble(fleet) is { } why) return why;
        var rows = Mine.ToList();
        int at = rows.FindIndex(f => f.Key == fleet.Key);
        if (at >= 0) rows[at] = fleet; else rows.Add(fleet);
        return Write(rows);
    }

    /// <summary>내 함대를 지운다. 이미 쓴 발견물 · 퀘스트에는 베껴 담은 것이 남는다.</summary>
    public static string? Delete(string key) => Write([.. Mine.Where(f => f.Key != key)]);

    /// <summary>그 이름을 쓸 수 없는 까닭 — 「[해전]」 줄이 이름으로 가리키므로 겹치거나 줄의 낱말과 섞이면 안 된다.</summary>
    private static string? NameTrouble(Fleet fleet)
    {
        string name = fleet.Name.Trim();
        if (name.Length == 0) return "함대 이름이 비었습니다";
        if (name != fleet.Name || name.Contains('\n')) return "함대 이름 앞뒤의 빈칸이나 줄바꿈을 빼 주세요";
        if ($" {name} ".Contains(" 제독 ") || $" {name} ".Contains(" 배 ")) return "함대 이름에 「제독」 · 「배」를 따로 떨어진 낱말로 쓸 수 없습니다";
        if (int.TryParse(name, out _)) return "함대 이름을 숫자로만 지을 수 없습니다";
        if (UserDiscoveries.Monsters.Any(m => m.Name == name)) return $"「{name}」 은 바다 괴물 이름입니다";
        return All.Any(f => f.Key != fleet.Key && f.Name == name) ? $"「{name}」 함대가 이미 있습니다" : null;
    }

    private static string? Write(List<Fleet> rows)
    {
        if (Broken is { } broken) return $"내 함대 파일이 깨져 있어 덮어쓰지 않았습니다({UserPath}) — {broken}";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(UserPath)!);
            string part = UserPath + ".part";
            File.WriteAllText(part, JsonSerializer.Serialize(new TableCache.Cached<Snapshot>("", new Snapshot(rows), "내 함대"), Pretty));
            File.Move(part, UserPath, overwrite: true);
            _mine = rows;
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ex.Message; }
    }
}
