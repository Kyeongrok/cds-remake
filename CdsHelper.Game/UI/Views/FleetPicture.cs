using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CdsHelper.Game.Engine.Sea;
using CdsHelper.Game.Local.Helpers;
using CdsHelper.Support.Local.Models;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 함대 그림 — 해전 화면처럼 바다 위에 배들을 대열로 세우고, 곁에 제독의 초상화를 둔다. 해전 넣기 창 · 함대 창이 함께 쓴다.
/// </summary>
/// <remarks>
/// 자리 · 방향 · 배 그림은 해전과 같은 셈(<see cref="SeaBattle.Place"/> · <see cref="SeaCombatDialog.ScreenOf"/>)이다.
/// 적의 대열은 싸울 때 굴리므로 여기서는 한 대열(<see cref="Formation"/>)로 고정해 보인다.
/// </remarks>
internal sealed class FleetPicture : StackPanel
{
    /// <summary>보여 줄 대열 — 좁은 칸에 여덟 척이 다 드는 「둘러싸기」.</summary>
    private const int Formation = 1;

    /// <summary>해전 판에서 잘라 보일 자리 — 위 편 기함(11, 3)과 호위 일곱이 든다.</summary>
    private const double CropX = 288, CropY = 70, CropWidth = 288, CropHeight = 224;

    private readonly CombatArt? _art = CombatArt.Open();
    private readonly Canvas _sea = new() { Width = CropWidth, Height = CropHeight, ClipToBounds = true, Background = Brushes.SteelBlue };
    private readonly Image _face = new() { Width = 96, Height = 110, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _name = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };

    public FleetPicture()
    {
        Orientation = Orientation.Horizontal;
        Children.Add(new Border { BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Top, Child = _sea });
        Children.Add(new StackPanel { Width = 200, Margin = new Thickness(12, 0, 0, 0), Children = { _face, _name } });
    }

    /// <summary>비운다.</summary>
    public void Clear()
    {
        _sea.Children.Clear();
        _face.Source = null;
        _name.Text = "";
    }

    /// <summary>제독과 배들을 그린다. 바다 괴물이면 괴물 그림 하나다.</summary>
    public void Show(Engine.Game game, int person, int nation, IReadOnlyList<FleetShip>? ships)
    {
        Clear();
        bool monster = SeaTerms.IsMonster(person);
        _name.Text = FleetView.PersonName(game, person);
        if (!monster)
        {
            _face.Source = game.PersonFace(person) is { } face ? Portraits.Bitmap(face) : null;
            string job = game.PersonTemplates?.Find(person)?.JobName ?? "";
            _name.Text += (job.Length > 0 ? $"\n{job}" : "") + $"\n{FleetView.NationName(game, FleetView.CaptainOf(game, person).Nation)}";
        }

        if (_art == null) return;
        // 바다는 해전 판의 (0x40, 0x20) 에 깔린다.
        Put(_art.Sea(), 0x40, 0x20, CombatArt.SeaWidth, CombatArt.SeaHeight);
        // 아군이 아래면 적은 위 편이다 — 모두 아래(3)를 보고 선다.
        var battle = new SeaBattle(new Random(1), 0, 1) { OurSide = 2, Monster = monster };
        if (monster)
        {
            Put(MonsterPath(_art, battle, person),
                CropX + (CropWidth - CombatArt.MonsterSize) / 2, CropY + (CropHeight - CombatArt.MonsterSize) / 2,
                CombatArt.MonsterSize, CombatArt.MonsterSize);
            return;
        }

        var built = FleetView.Sample(game, person, nation, ships);
        for (int slot = 0; slot < built.Count; slot++)
        {
            var s = built[slot];
            var placed = battle.Place(false, slot, s.HullName, s.Speed, s.Sails, s.Hull, formation: Formation);
            var (x, y) = SeaCombatDialog.ScreenOf(placed.X, placed.Y);
            Put(_art.Ship(s.Hull, SeaCombatDialog.FrameOf(placed.Way)), x, y - 12, CombatArt.ShipSize, CombatArt.ShipSize,
                $"{(slot == 0 ? "기함" : $"{slot + 1}번")} {s.HullName}");
            // 기함 표시 A — 해전 화면과 같은 자리다.
            if (slot == 0) Put(_art.Path_("dot-01"), x + 8, y, 8, 8);
        }
    }

    /// <summary>물 위에 떠 있는 괴물 그림 — 위 편에 선 꼴이다.</summary>
    private static string? MonsterPath(CombatArt art, SeaBattle battle, int person)
    {
        var head = battle.PlaceMonster(person);
        return art.Monster(head.Art, head.Way * MonsterMotions.FramesPerWay + 3);
    }

    /// <summary>목록 줄 — 왼쪽에 작은 얼굴(괴물이면 괴물 그림), 오른쪽에 글. 인물이 없으면(−1) 얼굴 자리를 비운다.</summary>
    public static FrameworkElement Line(Engine.Game game, int person, string text)
    {
        ImageSource? art = null;
        if (SeaTerms.IsMonster(person))
            art = CombatArt.Open() is { } combat
                ? SeaCombatDialog.Bitmap(MonsterPath(combat, new SeaBattle(new Random(1), 0, 1) { OurSide = 2, Monster = true }, person)) : null;
        else if (person >= 0 && game.PersonFace(person) is { } face) art = Portraits.Bitmap(face);
        var image = new Image { Source = art, Width = 30, Height = 36, Margin = new Thickness(0, 1, 8, 1) };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children = { image, new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center } },
        };
    }

    /// <summary>해전 판 자리(x, y)에 그림 한 장을 놓는다.</summary>
    private void Put(string? path, double x, double y, double width, double height, string? tip = null)
    {
        if (SeaCombatDialog.Bitmap(path) is not { } source) return;
        var image = new Image { Source = source, Width = width, Height = height, ToolTip = tip };
        RenderOptions.SetBitmapScalingMode(image, GameUi.SpriteScaling);
        Canvas.SetLeft(image, x - CropX);
        Canvas.SetTop(image, y - CropY);
        _sea.Children.Add(image);
    }
}
