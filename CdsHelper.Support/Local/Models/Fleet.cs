using System.Text.Json.Serialization;

namespace CdsHelper.Support.Local.Models;

/// <summary>
/// 함대 — <b>제독 한 사람과 배들</b>(<see cref="FleetShip"/>). 커스텀 발견물 · 추가 퀘스트의 「[해전]」이 이것을 부른다.
/// </summary>
/// <remarks>
/// 원본에는 함대 자료가 없다. 적장 인물의 나라 · 능력과 그 해로 싸울 때마다 배를 짓는다(<c>0x00440D90</c>).
/// <see cref="Ships"/> 가 비었으면 그 셈 그대로다 — 척수 · 선체 · 대포 · 승원이 제독이 셀수록 는다.
/// </remarks>
/// <param name="Key">고유 id. 앱에 실린 것은 ASCII 이름, 사람이 지은 것은 UUID 다.</param>
/// <param name="Name">함대 이름.</param>
/// <param name="Admiral">제독 인물 번호.</param>
/// <param name="Nation">배를 짓는 나라 — 선체와 대포 등급이 이것으로 갈린다. −1 이면 제독의 나라다.</param>
/// <param name="Ships">배들(여덟 척까지, 첫 척이 기함). 비었으면 저절로 짓는다.</param>
/// <param name="Note">풀이.</param>
public sealed record Fleet(
    string Key, string Name, int Admiral, int Nation = -1, List<FleetShip>? Ships = null, string Note = "")
{
    /// <summary>한 함대의 배 수 상한 — 해전 판의 한 편이 여덟 척이다.</summary>
    public const int MaxShips = 8;

    /// <summary>배를 저절로 짓는 함대인지.</summary>
    [JsonIgnore] public bool AutoShips => Ships is not { Count: > 0 };
}
