using System.Text.Json.Serialization;

namespace CdsHelper.Support.Local.Models;

/// <summary>
/// 선박 — <b>고유 id 가 붙은 배 한 종류</b>. 같은 코구라도 대포가 다르면 「순찰용 코구」 · 「전투용 코구」처럼 다른 선박이다.
/// </summary>
/// <remarks>함대(<see cref="Fleet"/>)와 적 함대의 편성은 배의 값을 직접 적지 않고 이 id 를 가리킨다.</remarks>
/// <param name="Id">고유 id. 앱에 실린 것은 「cog-culverin」 같은 ASCII, 사람이 만든 것은 「ship-…」 이다.</param>
/// <param name="Name">선박 이름.</param>
/// <param name="Spec">선체와 값들 — 빈 칸 없이 다 적는다.</param>
/// <param name="Note">풀이.</param>
public sealed record ShipDesign(string Id, string Name, FleetShip Spec, string Note = "")
{
    /// <summary>함대에 넣을 배 한 척 — id 와 함께 값도 베껴 담아, 이 선박이 없는 PC 에서도 같은 배가 나온다.</summary>
    [JsonIgnore] public FleetShip Ship => Spec with { ShipId = Id };
}
