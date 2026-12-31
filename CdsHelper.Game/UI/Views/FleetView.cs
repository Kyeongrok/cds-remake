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

    /// <summary>제독과 배를 글로 편다. 배는 굴림이 들어 있어 한 번 지어 본 보기다.</summary>
    public static string Describe(Engine.Game game, int person, int nation, IReadOnlyList<FleetShip>? ships)
    {
        var who = CaptainOf(game, person);
        int year = game.Player.Date.Year;
        string job = game.PersonTemplates?.Find(person)?.JobName ?? "";
        var text = new StringBuilder();
        // 능력은 날값(보이는 값 + 1)이라 하나 뺀다.
        text.AppendLine($"제독 {PersonName(game, person)}{(job.Length > 0 ? $" [{job}]" : "")} — 무력 {who.Might - 1} · 지력 {who.Mind - 1} · 매력 {who.Charm - 1} · 운 {who.Luck - 1}"
                        + $" · 포술 {who.Gunnery} · 검술 {who.Sword} · 사격술 {who.Shooting}");
        text.AppendLine($"배를 짓는 나라 {NationName(game, nation >= 0 ? nation : who.Nation)}");

        bool auto = ships is not { Count: > 0 };
        var built = EnemyFleet.Build(who, year, new Random(1), custom: ships, nation: nation);
        if (auto)
        {
            int least = Math.Clamp(who.Might / 14, 1, SeaBattle.PerSide);
            int most = who.Job is EnemyFleet.PirateJob or EnemyFleet.SoldierJob or EnemyFleet.ConquerorJob
                ? Math.Min(least + 1, SeaBattle.PerSide) : least;
            text.AppendLine($"{year}년 {(least == most ? $"{least}" : $"{least}~{most}")}척 — 제독 능력과 연도로 저절로 짓습니다. 아래는 한 번 지어 본 보기입니다.");
        }
        else text.AppendLine($"{built.Count}척 — 정한 배입니다. 「자동」 칸은 제독 능력으로 굴리므로 싸울 때마다 조금 다릅니다.");

        for (int i = 0; i < built.Count; i++)
        {
            var s = built[i];
            text.AppendLine($"  {(i == 0 ? "기함" : $"{i + 1}번")} {s.HullName} — 내구 {s.Hp} · 추진 {s.Speed} · 용량 {s.Capacity} · 돛 {SailText(s.Sails)}"
                            + $" · {(s.Guns > 0 ? $"{Cannon.Of(s.Gun)?.Name} {s.Guns}문" : "대포 없음")} · 승원 {s.Crew}"
                            + (s.Figurehead >= 0 ? $" · 선수상 {Figureheads.ShortName(s.Figurehead)}" : ""));
        }
        return text.ToString().TrimEnd();
    }

    private static string SailText(int[] sails)
    {
        var words = sails.Where(v => v != Ship.NoSail).Select(v => Ship.SailNames[v]).ToList();
        return words.Count > 0 ? string.Join("+", words) : "없음";
    }
}
