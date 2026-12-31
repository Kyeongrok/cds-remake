using System.Text;
using CdsHelper.Game.Engine.Sea;
using CdsHelper.Game.Local.Helpers;
using CdsHelper.Support.Local.Models;

namespace CdsHelper.Game.UI.Views;

/// <summary>함대 풀이 — 제독 능력과 그 해에 나올 배들. 개발 창 「함대」 · 함대 창 · 해전 넣기 창이 함께 쓴다.</summary>
internal static class FleetView
{
    /// <summary>해전이 쓰는 것과 같은 적장 값(<see cref="Encounter.CaptainOf(int, IReadOnlyList{int}, IReadOnlyList{int}, int?, int?, int?, int?)"/>).</summary>
    public static Captain CaptainOf(Engine.Game game, int id)
    {
        var row = RowOf(game, id);
        var template = game.PersonTemplates?.Find(id);
        return Encounter.CaptainOf(id, row?.Stats, row?.Skills, template?.Nation, template?.Job, template?.Face, template?.Blood);
    }

    private static PersonTable.Row? RowOf(Engine.Game game, int id) => (game.World?.Table ?? PersonTable.Open()).Find(id);

    public static string PersonName(Engine.Game game, int id) => RowOf(game, id)?.Name is { Length: > 0 } name ? name : $"인물 {id}";

    public static string NationName(Engine.Game game, int id) => game.Nations?.Find(id)?.Name is { Length: > 0 } name ? name : $"나라 {id}";

    /// <summary>제독이 이끌고 나올 수 있는 모든 편성(<see cref="EnemyFleet.LineupsOf"/>).</summary>
    public static List<EnemyFleet.Lineup> Lineups(Engine.Game game, int person, int nation) =>
        EnemyFleet.LineupsOf(CaptainOf(game, person), nation);

    /// <summary>지금 해에 나올 수 있는 편성들.</summary>
    public static List<EnemyFleet.Lineup> LineupsNow(Engine.Game game, int person, int nation) =>
        [.. Lineups(game, person, nation).Where(l => l.Covers(game.Player.Date.Year))];

    /// <summary>편성을 함대의 배로 — 편성이 가리키는 선박들이다. 문수 · 승원은 선박에 적힌 값이다.</summary>
    public static List<FleetShip> ShipsOf(EnemyFleet.Lineup lineup) =>
        [.. lineup.Slots.Select(s => ShipTable.Find(s.ShipId)?.Ship ?? ShipTable.Stock(s.Hull))];

    /// <summary>편성에 든 배의 선박 이름.</summary>
    public static string ShipName(EnemyFleet.Slot s) => ShipTable.Find(s.ShipId)?.Name ?? Hull.Table[s.Hull].Name;

    /// <summary>편성의 연도 구간 글.</summary>
    public static string YearsText(EnemyFleet.Lineup l) =>
        (l.From, l.To) switch
        {
            (int.MinValue, int.MaxValue) => "모든 해",
            (int.MinValue, _) => $"{l.To}년까지",
            (_, int.MaxValue) => $"{l.From}년부터",
            _ => $"{l.From}~{l.To}년",
        };

    /// <summary>「코구 4 · 카락 1」 — 같은 것끼리 센다.</summary>
    public static string CountText(IEnumerable<string> names) =>
        string.Join(" · ", names.GroupBy(n => n).Select(g => $"{g.Key} {g.Count()}"));

    public static string RangeText(int least, int most) => least == most ? $"{least}" : $"{least}~{most}";

    /// <summary>보여 줄 배들 — 정한 배가 없으면 지금 해에 나올 첫 편성이다.</summary>
    public static List<EnemyFleet.Ship> Sample(Engine.Game game, int person, int nation, IReadOnlyList<FleetShip>? ships)
    {
        if (ships is not { Count: > 0 } && LineupsNow(game, person, nation).FirstOrDefault() is { } first) ships = ShipsOf(first);
        return EnemyFleet.Build(CaptainOf(game, person), game.Player.Date.Year, new Random(1), custom: ships, nation: nation);
    }

    /// <summary>제독과 배를 글로 편다. 배를 정하지 않은 함대면 나올 수 있는 편성을 편다.</summary>
    /// <param name="only">이 편성만 편다. null 이면 지금 해에 나올 것 모두다.</param>
    public static string Describe(Engine.Game game, int person, int nation, IReadOnlyList<FleetShip>? ships, EnemyFleet.Lineup? only = null)
    {
        var who = CaptainOf(game, person);
        int year = game.Player.Date.Year;
        string job = game.PersonTemplates?.Find(person)?.JobName ?? "";
        var text = new StringBuilder();
        // 능력은 날값(보이는 값 + 1)이라 하나 뺀다.
        text.AppendLine($"제독 {PersonName(game, person)}{(job.Length > 0 ? $" [{job}]" : "")} — 무력 {who.Might - 1} · 지력 {who.Mind - 1} · 매력 {who.Charm - 1} · 운 {who.Luck - 1}"
                        + $" · 포술 {who.Gunnery} · 검술 {who.Sword} · 사격술 {who.Shooting}");
        text.AppendLine($"배를 고르는 나라 {NationName(game, nation >= 0 ? nation : who.Nation)}");

        void Line(int i, string hull, int hp, int speed, int capacity, int[] sails, int gun, string guns, string crew, int figurehead) =>
            text.AppendLine($"  {(i == 0 ? "기함" : $"{i + 1}번")} {hull} — 내구 {hp} · 추진 {speed} · 용량 {capacity} · 돛 {SailText(sails)}"
                            + $" · {(gun >= 0 ? $"{Cannon.Of(gun)?.Name} {guns}문" : "대포 없음")} · 승원 {crew}"
                            + (figurehead >= 0 ? $" · 선수상 {Figureheads.ShortName(figurehead)}" : ""));

        if (ships is { Count: > 0 })
        {
            var built = Sample(game, person, nation, ships);
            text.AppendLine($"{built.Count}척 — 정한 배입니다. 늘 이 값으로 나옵니다.");
            for (int i = 0; i < built.Count; i++)
                Line(i, ShipTable.NameOf(ships[i]), built[i].Hp, built[i].Speed, built[i].Capacity, built[i].Sails, built[i].Guns > 0 ? built[i].Gun : -1,
                     $"{built[i].Guns}", $"{built[i].Crew}", built[i].Figurehead);
            return text.ToString().TrimEnd();
        }

        var now = LineupsNow(game, person, nation);
        text.AppendLine(now.Count > 1 ? $"{year}년에는 편성 {now.Count}가지 가운데 하나가 같은 확률로 나옵니다."
                                      : $"{year}년에는 편성 한 가지가 나옵니다.");
        foreach (var lineup in only != null ? [only] : now)
        {
            text.AppendLine($"{YearsText(lineup)} · {lineup.Slots.Count}척");
            for (int i = 0; i < lineup.Slots.Count; i++)
            {
                var s = lineup.Slots[i];
                var hull = Hull.Table[s.Hull];
                Line(i, ShipName(s), hull.Hp, hull.Speed, hull.Capacity, hull.Sails, s.Gun, RangeText(s.GunsLeast, s.GunsMost), RangeText(s.CrewLeast, s.CrewMost), -1);
            }
        }
        return text.ToString().TrimEnd();
    }

    public static string SailText(int[] sails)
    {
        var words = sails.Where(v => v != Ship.NoSail).Select(v => Ship.SailNames[v]).ToList();
        return words.Count > 0 ? string.Join("+", words) : "없음";
    }
}
