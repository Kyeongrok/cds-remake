using CdsHelper.Game.Local.Helpers;
using CdsHelper.Support.Local.Models;

namespace CdsHelper.Game.Engine.Sea;

/// <summary>
/// 선적 — 함대의 짐이 배마다 얼마씩 실렸는지와, 배를 잃을 때 <b>함께 사라지는 짐</b>을 셈한다.
/// </summary>
/// <remarks>
/// 짐은 함대가 통째로 든다(<see cref="Player.CargoHold"/> · <see cref="Player.Supplies"/>) — 어느 배에 무엇이 실렸는지는 안 적는다.
/// 그래서 배를 잃는 <b>그때</b> 정한다: 그 배의 몫은 용량 비율이고, 보급품은 종류마다 그 비율만큼, 교역품은 무작위로 고른
/// 품목부터 몫이 찰 때까지 잃는다(버그 리포트 #157, 사용자 결정). 예전에는 배만 빠지고 짐이 다 남아 용량을 몇 배로 넘겼다.
/// </remarks>
public static class Shipping
{
    /// <summary>배와 함께 잃은 짐.</summary>
    /// <param name="Supplies">보급품마다 잃은 통 수(<see cref="SupplyKind"/> 차례).</param>
    /// <param name="Goods">잃은 교역품 — 종류와 갯수.</param>
    public sealed record Loss(IReadOnlyList<int> Supplies, IReadOnlyList<(int Kind, int Count)> Goods)
    {
        public bool Any => Goods.Count > 0 || Supplies.Any(n => n > 0);

        /// <summary>「후추 437 · 식량 87 · 물 87」.</summary>
        public string Text(GoodsTable? goods) => string.Join(" · ",
            Goods.GroupBy(g => g.Kind).Select(g => $"{goods?.Find(g.Key)?.Name ?? $"교역품 {g.Key}"} {g.Sum(x => x.Count)}")
                 .Concat(Supply.All.Where(s => Supplies[(int)s.Kind] > 0).Select(s => $"{s.Name} {Supplies[(int)s.Kind]}")));
    }

    /// <summary>
    /// 그 배들에 실린 짐을 덜어 낸다 — <b>함대에서 빼기 앞에</b> 부른다(용량 비율을 지금 함대로 센다).
    /// </summary>
    /// <remarks>남는 쪽을 내림으로 세므로, 넘치지 않던 함대는 배를 잃어도 용량을 안 넘는다.</remarks>
    public static Loss LoseWith(Player player, IReadOnlyCollection<Ship> ships, Random rng)
    {
        long total = player.Capacity;
        long rest = total - player.Ships.Where(ships.Contains).Sum(s => (long)s.UsableCapacity);
        var supplies = new int[Supply.Count];
        var goods = new List<(int, int)>();
        if (total <= 0 || rest >= total) return new Loss(supplies, goods);

        foreach (var supply in Supply.All)
        {
            int have = player.SupplyOf(supply.Kind), keep = (int)(have * rest / total);
            if (keep >= have) continue;
            supplies[(int)supply.Kind] = have - keep;
            player.SetSupply(supply.Kind, keep);
        }

        int quota = player.CargoCount - (int)(player.CargoCount * rest / total);
        while (quota > 0 && player.CargoHold.Count > 0)
        {
            int slot = rng.Next(player.CargoHold.Count);
            var cargo = player.CargoHold[slot];
            int take = Math.Min(quota, cargo.Count);
            player.UnloadCargo(slot, take);
            goods.Add((cargo.Kind, take));
            quota -= take;
        }
        return new Loss(supplies, goods);
    }
}
