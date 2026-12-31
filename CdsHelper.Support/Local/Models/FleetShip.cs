using System.Text.Json.Serialization;

namespace CdsHelper.Support.Local.Models;

/// <summary>
/// 함대(<see cref="Fleet"/>)에 든 배 한 척의 설계 — <b>선체가 바탕이고, 적은 칸만 그 배의 값으로 갈아 끼운다</b>.
/// </summary>
/// <remarks>
/// 비운 칸(null)은 저절로다 — 내구 · 추진 · 용량 · 돛은 선체 기본값, 대포 · 문수 · 승원은 싸울 때 제독 능력으로 굴린다
/// (원본 적 함대와 같은 셈). 갈아 끼운 값은 <see cref="ToShip"/> 이 <see cref="Ship"/> 으로 지으며 조선소 개조 한계 안으로 자른다.
/// </remarks>
/// <param name="HullKey">선체 id(<c>hulls.json</c> 의 Key — 「dhow」 · 「galleon」 …).</param>
/// <param name="Hp">최대 내구.</param>
/// <param name="Speed">추진력.</param>
/// <param name="Capacity">적재용량.</param>
/// <param name="Sails">마스트 셋의 돛(0 없음 · 1 삼각 · 2 사각).</param>
/// <param name="Gun">대포 갈래(<see cref="Cannon.All"/>). −1 이면 대포를 안 싣는다.</param>
/// <param name="Guns">대포 문수.</param>
/// <param name="Crew">탄 사람 수.</param>
/// <param name="Figurehead">선수상 번호(0~35).</param>
/// <param name="ShipId">이 배가 나온 선박(<see cref="ShipDesign"/>)의 id. 대본에서 되돌린 배처럼 선박이 없으면 null.</param>
public sealed record FleetShip(
    [property: JsonPropertyName("Hull")] string HullKey,
    int? Hp = null, int? Speed = null, int? Capacity = null, int[]? Sails = null,
    int? Gun = null, int? Guns = null, int? Crew = null, int? Figurehead = null,
    [property: JsonPropertyName("Ship")] string? ShipId = null)
{
    /// <summary>필요승원의 몇 배까지 태우는지 — 원본 적 배의 상한이다(<c>0x004417A2</c>).</summary>
    public const int CrewLimit = 5;

    /// <summary>선체 번호(0~7). 모르는 선체면 −1.</summary>
    [JsonIgnore] public int HullId => Array.FindIndex(Hull.Rows, r => r.Key == HullKey);

    /// <summary>선체 이름.</summary>
    [JsonIgnore] public string HullName => HullId is >= 0 and var id ? Hull.Rows[id].Name : HullKey ?? "";

    /// <summary>선체 기본값에서 하나라도 갈아 끼웠는지.</summary>
    [JsonIgnore] public bool Customized =>
        Hp != null || Speed != null || Capacity != null || Sails != null || Gun != null || Guns != null || Crew != null || Figurehead != null;

    /// <summary>선체 번호로 기본 배 하나.</summary>
    public static FleetShip Of(int hullId) => new(Hull.Rows[Math.Clamp(hullId, 0, Hull.Rows.Length - 1)].Key);

    /// <summary>배로 짓는다 — 개조 한계 · 마스트 수를 넘는 값은 잘린다. 모르는 선체면 null.</summary>
    public Ship? ToShip()
    {
        if (HullId is not (>= 0 and var id)) return null;
        var hull = Hull.FromTable(id);
        var stats = Ship.Stats.Of(hull);
        int[]? sails = Sails == null ? null
            : [.. Enumerable.Range(0, Ship.MastSlots).Select(i => i < hull.MaxMasts && i < Sails.Length ? Sails[i] : Ship.NoSail)];
        return new Ship(hull, stats: stats with
        {
            MaxHp = Hp ?? stats.MaxHp,
            Speed = Speed ?? stats.Speed,
            Capacity = Capacity ?? stats.Capacity,
            Sails = sails ?? stats.Sails,
            Turrets = hull.GunsCeiling,
            Gun = Gun ?? -1,
            Guns = Guns ?? 0,
            Figurehead = Figurehead,
        });
    }
}
