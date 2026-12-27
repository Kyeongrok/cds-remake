using CdsHelper.Game.Local.Helpers;
using CdsHelper.Support.Local.Helpers;

namespace CdsHelper.Game.Engine.Town;

/// <summary>
/// 힌트 하나를 <b>두말없이 받아 줄 후원자</b>를 가까운 순으로 고른다 — 「향상된 힌트 보기」의 초상화 줄(요청).
/// </summary>
/// <remarks>
/// 원본에 없는 것이라 새 굴림은 없고, 설득(<see cref="Persuasion"/>)이 보는 관문을 미리 대 볼 뿐이다 —
/// 지금 자리에 앉아 있고 · 그 갈래를 좋아하고(두말없이 원조) · 안목이 등급에 닿고 · 지금 명성으로 문을 지나고 · 기분이 상해 있지 않은 사람.
/// 말솜씨로 넘기는 사람(<see cref="Persuasion.Talks"/>)은 굴림이라 안 넣는다. 아직 지도에 없는 도시의 사람도 뺀다.
/// </remarks>
public static class PatronFinder
{
    /// <summary>교회 건물 코드 — 문지기가 첫 만남의 명성을 안 본다.</summary>
    private const int ChurchCode = 3;

    private const int PalaceCode = 2;

    /// <summary>명성이 모자라 어느 후원자도 못 받아 주는 이야기인지(<see cref="Persuasion.Weight"/> 2).</summary>
    public static bool TooBig(Game game, HintTable.Hint hint) => Persuasion.Weight(hint.Grade, game.Player.Fame) == 2;

    /// <summary>그 힌트를 받아 줄 후원자들 — <paramref name="from"/>(지도 칸)에서 가까운 차례. 자리를 모르면 표 차례다.</summary>
    public static List<SponsorTable.Sponsor> For(Game game, HintTable.Hint hint, (double X, double Y)? from)
    {
        if (game.Sponsors is not { KnowsSeats: true } table || TooBig(game, hint)) return [];
        int year = game.Player.Date.Year;
        return [.. table.Sponsors
            .Where(s => Persuasion.Likes(s.Tastes, hint.Category) && Persuasion.Grasps(s.Eye, hint.Grade)
                        && table.IsSeated(s, year) && game.CityVisible(s.City) && LetsIn(game, s) && !Sulks(game, s))
            .OrderBy(s => from is { } at && GameMapCoords.TryCityCell(s.City, out double x, out double y)
                          ? Far(at.X, at.Y, x, y) : double.MaxValue)];
    }

    /// <summary>
    /// 지금 명성으로 만날 수 있는지 — 처음이면 문지기(안목 x 왕궁 100 · 그 밖 70, 교회는 안 본다), 설득하러 갈 때마다 집사
    /// (<see cref="Palace.Admitted"/>)가 본다. 만나는 명성을 따로 적은 사람은 그 값 하나다.
    /// </summary>
    private static bool LetsIn(Game game, SponsorTable.Sponsor s)
    {
        int fame = game.Player.Fame, seat = SponsorTable.SeatOf(s);
        if (s.HasMeetFame) return fame >= s.MeetFame;
        if (!Palace.Admitted(s.Eye, fame)) return false;
        return seat == ChurchCode || game.HasMetPatron(s.Name) || fame >= s.Eye * (seat == PalaceCode ? 100 : 70);
    }

    /// <summary>기분이 상해 있는지 — 적힌 이름은 patrons.json 꼴(빈칸)이라 표 이름(가운뎃점)과 둘 다 본다.</summary>
    private static bool Sulks(Game game, SponsorTable.Sponsor s) =>
        game.Player.IsSulking(s.Name) || game.Player.IsSulking(s.Name.Replace('·', ' '));

    /// <summary>두 칸 사이 — 세계는 동서로 이어져 있다.</summary>
    private static double Far(double ax, double ay, double bx, double by)
    {
        double dx = Math.Abs(ax - bx) % PersonWorld.WorldWidth;
        if (dx > PersonWorld.WorldWidth / 2.0) dx = PersonWorld.WorldWidth - dx;
        return Math.Sqrt(dx * dx + (ay - by) * (ay - by));
    }
}
