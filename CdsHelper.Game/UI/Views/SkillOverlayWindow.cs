using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using CdsHelper.Game.Local.Helpers;
using CdsHelper.Game.Local.Settings;
using CdsHelper.Support.Local.Models;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 기능·언어 쪽지 창 — 도시에 들어가면 <b>도시 그림 왼쪽</b>에 뜬다.
/// </summary>
/// <remarks>
/// 햄버거의 「기능·언어」 창(<see cref="SkillBoardDialog"/>)을 개발 창 체크상자
/// (<see cref="Local.Settings.GameSettings.ShowSkillOverlay"/>)로 켜고 끄는 겹쳐 보기로 옮긴 것이다.
/// 함대 쪽지(<see cref="FleetLabelWindow"/>)와 같은 꼴로 도시 창 밖에 제 창으로 붙고, 끌어 옮기면
/// 그 거리를 기억해 다음 도시에서도 그 자리에 뜬다. 초점은 뺏지 않는다.
/// </remarks>
public sealed class SkillOverlayWindow : Window
{
    /// <summary>도시 창과 쪽지 사이.</summary>
    private const double Gap = 10;

    /// <summary>주인 창 왼쪽 위에서 잰 자리. 끌어 옮긴 자리는 설정에 적어 게임을 다시 켜도 그대로다.</summary>
    private static double _dx = Local.Settings.GameSettings.NotePlace(NoteName)?.Dx ?? double.NaN,
                          _dy = Local.Settings.GameSettings.NotePlace(NoteName)?.Dy ?? 0;

    /// <summary>설정에 자리를 적을 때 쓰는 이름.</summary>
    private const string NoteName = "Skill";

    private readonly Window _anchor;
    private readonly Border _frame;
    private readonly double _fontSize;

    /// <summary>막대 너비(글자 크기에 비례). 숫자가 막대 안에 들어가 짧게 둔다.</summary>
    private double BarWidth => _fontSize * 2.4;

    /// <summary>막대 색 — 누구 값이든 한 색이다(바랜 양피지).</summary>
    private static readonly SolidColorBrush BarFill = Brush("#F2E4C8");

    private SkillOverlayWindow(Window anchor, double fontSize)
    {
        _anchor = anchor;
        _fontSize = fontSize;

        Title = "기능·언어";
        Owner = GameWindow.Alive(anchor, this);
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Cursor = Cursors.SizeAll;

        // 배경은 투명하게 — 도시 그림 옆 바다가 비친다. 글씨는 함대 쪽지처럼 흰 굵은 글씨에 까만 그림자다.
        // 완전히 투명한 자리는 마우스가 새므로 거의 투명한 바탕을 깔아 끌기를 받는다.
        _frame = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x01, 0x00, 0x00, 0x00)),
            Padding = new Thickness(4),
        };
        Content = _frame;

        // 제목 줄만 끌 수 있고 나머지 클릭은 뒤로 넘긴다.
        OverlayNotes.PassClicks(this, 4 + fontSize * 1.4);

        // 눌러 끈다. 놓으면 새 자리를 적어 두고 초점을 도시 창에 돌려준다.
        MouseLeftButtonDown += (_, _) =>
        {
            DragMove();
            _dx = Left - _anchor.Left;
            _dy = Top - _anchor.Top;
            Local.Settings.GameSettings.SetNotePlace(NoteName, _dx, _dy);
            _anchor.Activate();
        };

        anchor.LocationChanged += OnAnchorMoved;
        anchor.SizeChanged += OnAnchorMoved;
        // 동영상이 도는 동안에는 걷어 둔다(OverlayNotes).
        OverlayNotes.Changed += Apply;
        Closed += (_, _) =>
        {
            _closed = true;
            OverlayNotes.Changed -= Apply;
            anchor.LocationChanged -= OnAnchorMoved;
            anchor.SizeChanged -= OnAnchorMoved;
        };
        SizeChanged += (_, _) => Place();
    }

    private void OnAnchorMoved(object? sender, EventArgs e) => Place();

    /// <summary>주인 창 왼쪽에 쪽지를 띄운다.</summary>
    public static SkillOverlayWindow Attach(Window anchor, Engine.Game game, double fontSize)
    {
        var note = new SkillOverlayWindow(anchor, fontSize);
        note.Refresh(game);
        note.Show();
        note.Place();
        note.Apply();
        return note;
    }

    /// <summary>지금 제독·부하 값으로 판을 다시 짓는다(술집에서 부하를 들이고 돌아왔을 때 따위).</summary>
    public void Refresh(Engine.Game game)
    {
        var people = PersonTable.Shared;
        string? hint = GameSettings.ShowContractHintOverlay
            ? game.Player.Contract is { } contract ? game.HintName(contract.Hint) : "없음"
            : null;
        var skills = GameSettings.ShowSkillOverlay ? SkillBoardDialog.Build(game.Player, people, language: false) : null;
        var tongues = GameSettings.ShowSkillOverlay ? SkillBoardDialog.Build(game.Player, people, language: true) : null;
        var land = GameSettings.ShowSkillOverlay ? LandLevels(game.Player) : null;

        // 도시 창이 다시 활성화될 때마다(대사 창이 닫힐 때마다) 불린다 — 보일 것이 그대로면 판을 다시 짓지 않는다.
        // 새로 지으면 창이 제 크기를 다시 재며 한 번 꿀렁거린다.
        string shown = string.Join("|", new[] { hint ?? "-" }
            .Concat((skills ?? []).Select((i, at) => $"{i.Name}={InEffect(i, at)}/{i.BestLevel}"))
            .Concat((tongues ?? []).Select(i => $"{i.Name}={i.BestLevel}"))
            .Concat((land ?? []).Select(i => $"L{i.Name}={i.Level}"))
            .Append(skills == null ? "-" : "+"));
        if (shown == _shown) return;
        _shown = shown;

        var content = new StackPanel();
        if (hint != null)
        {
            content.Children.Add(Text("현재 계약 힌트"));
            content.Children.Add(Text(hint));
        }

        // 기능·언어는 제 체크상자가 따로 있다 — 계약 힌트만 켰으면 힌트만 낸다.
        if (skills != null && tongues != null && land != null)
        {
            var columns = new StackPanel { Orientation = Orientation.Horizontal };
            // 기능 밑에 육상전 값을 따로 둔다 — 위 막대는 부하 넷 중 제일 높은 값이지만
            // 육상전 병종은 제독과 부관만 견준다(버그 리포트 #110).
            var left = new StackPanel();
            // 기능은 <b>그 기능을 쓰는 자리</b>만 견준 값을 밝게 채운다 — 원본은 기능마다 제독과 정해진 한 자리를 견준다(0x0047CCA0,
            // 항해술은 항해사 · 측량은 측량사 · 검술은 부관 …). 다른 자리 부하가 더 높으면 그 몫은 흐리게 잇는다 — 도서관 책 읽기만
            // 네 자리를 다 본다. 전에는 다섯 중 제일 높은 값만 내어, 측량사로 옮긴 사람의 항해술 3 이 그대로 보였다(버그 리포트 #148).
            left.Children.Add(Column("기능", skills.Select((i, at) => (i.Name, InEffect(i, at), (int)i.BestLevel))));
            var landColumn = Column("육상전(제독·부관)", land.Select(i => (i.Name, i.Level, i.Level)));
            landColumn.Margin = new Thickness(0, _fontSize * 0.6, _fontSize * 1.2, 0);
            left.Children.Add(landColumn);
            columns.Children.Add(left);
            columns.Children.Add(Column("언어", tongues.Select(i => (i.Name, (int)i.BestLevel, (int)i.BestLevel))));
            content.Children.Add(columns);
        }

        _frame.Child = content;
    }

    /// <summary>지금 판에 보이는 것을 한 줄로 적은 것 — 같으면 다시 안 짓는다.</summary>
    private string? _shown;

    /// <summary>
    /// 육상전 병종을 가르는 검술 · 사격술 · 포술 — 전투가 쓰는 그대로 <b>제독과 부관 자리(0번)</b>만
    /// 견준 값이다(<see cref="Engine.Land.LandRoster.For"/>, 원본 <c>0x00446F70</c>). 3 이면 그 갈래가
    /// 중장기병 · 머스켓총대 · 캐논포병으로, 셋 다 3 이면 제독이 무적제독으로 선다.
    /// </summary>
    private static List<(string Name, int Level)> LandLevels(Player player)
    {
        var roster = Engine.Land.LandRoster.For(player, player.MateInfoAt(0));
        return
        [
            (Skill.Names[Skill.Sword], roster.LevelAt(Engine.Land.LandRoster.Melee)),
            (Skill.Names[Skill.Shooting], roster.LevelAt(Engine.Land.LandRoster.Shot)),
            (Skill.Names[Skill.Gunnery], roster.LevelAt(Engine.Land.LandRoster.Cannon)),
        ];
    }

    /// <summary>
    /// 그 기능을 실제로 쓰는 값 — 제독과, 그 기능을 맡는 자리(<see cref="PersonInfoMenu.ActiveSkill"/>)의 부하 가운데 높은 쪽.
    /// 맡는 자리가 정해지지 않은 기능(웅변 · 역사학 · 신학)은 다섯 중 제일 높은 값 그대로다.
    /// </summary>
    private static int InEffect(SkillDisplayItem item, int skill)
    {
        byte[] mates = [item.AdjutantLevel, item.NavigatorLevel, item.SurveyorLevel, item.InterpreterLevel];
        if (!Enumerable.Range(0, mates.Length).Any(slot => PersonInfoMenu.ActiveSkill(slot, skill))) return item.BestLevel;
        int best = item.PlayerLevel;
        for (int slot = 0; slot < mates.Length; slot++)
            if (PersonInfoMenu.ActiveSkill(slot, skill)) best = Math.Max(best, mates[slot]);
        return best;
    }

    /// <summary>쓰이지 않는 몫 — 흐린 막대.</summary>
    private static readonly SolidColorBrush BarIdle = new(Color.FromArgb(0x70, 0xF2, 0xE4, 0xC8));

    /// <summary>
    /// 한 갈래(기능·언어·육상전) — 이름 · 값을 안에 적은 막대. <c>Level</c> 까지 밝게 채우고, <c>Held</c> 가 더 크면 그 몫을 흐리게 잇는다.
    /// </summary>
    private Grid Column(string title, IEnumerable<(string Name, int Level, int Held)> source)
    {
        var items = source.ToList();
        var grid = new Grid { Margin = new Thickness(0, 0, _fontSize * 1.2, 0) };
        for (int c = 0; c < 2; c++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var head = Text(title);
        head.Margin = new Thickness(0, 0, 0, _fontSize * 0.2);
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumnSpan(head, 2);
        grid.Children.Add(head);

        for (int i = 0; i < items.Count; i++)
        {
            var (itemName, itemLevel, itemHeld) = items[i];
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            int row = i + 1;

            var name = Text(itemName);
            name.Margin = new Thickness(0, 0, _fontSize * 0.6, 0);
            // 막대 — 3 이 가득이다. 빈 자리는 옅은 반투명이라 바탕이 비친다. 값은 막대 한가운데에 적는다.
            double full = BarWidth, filled = full * Math.Clamp(itemLevel / 3.0, 0, 1), held = full * Math.Clamp(itemHeld / 3.0, 0, 1);
            var bar = new Grid
            {
                Width = full,
                Height = _fontSize * 1.05,
                Margin = new Thickness(0, 1, 0, 1),
                VerticalAlignment = VerticalAlignment.Center,
            };
            bar.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)),
                BorderBrush = Brushes.Black,
                BorderThickness = new Thickness(1),
            });
            if (held > filled)
                bar.Children.Add(new Border
                {
                    Width = held,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Background = BarIdle,
                    BorderBrush = Brushes.Black,
                    BorderThickness = new Thickness(1),
                });
            if (filled > 0)
                bar.Children.Add(new Border
                {
                    Width = filled,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Background = BarFill,
                    BorderBrush = Brushes.Black,
                    BorderThickness = new Thickness(1),
                });
            var level = Text(itemLevel.ToString());
            level.FontSize = _fontSize * 0.8;
            level.HorizontalAlignment = HorizontalAlignment.Center;
            bar.Children.Add(level);

            Grid.SetRow(name, row);
            Grid.SetRow(bar, row);
            Grid.SetColumn(bar, 1);
            grid.Children.Add(name);
            grid.Children.Add(bar);
        }
        return grid;
    }

    /// <summary>
    /// 함대 쪽지(<see cref="FleetLabelWindow"/>)와 같은 글씨 — 흰 굵은 글씨에 까만 그림자.
    /// 지을 때 번역해 둔다 — 윈도 글자 훅에 맡기면 한국어 크기로 한 번 잰 뒤 다시 재서 창이 꿀렁거린다.
    /// </summary>
    private TextBlock Text(string text) => new()
    {
        Text = Lang.T(text),
        FontSize = _fontSize,
        FontWeight = FontWeights.Bold,
        Foreground = Brushes.White,
        VerticalAlignment = VerticalAlignment.Center,
        Effect = new DropShadowEffect
        {
            Color = Colors.Black,
            ShadowDepth = 1.5,
            BlurRadius = 3,
            Opacity = 1,
        },
    };

    private static SolidColorBrush Brush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));

    /// <summary>사건이 도는 동안 감춘다 — 함대 쪽지와 같다.</summary>
    public void Shade(bool on)
    {
        _wanted = !on;
        Apply();
    }

    /// <summary>사건으로 감추지 않았는지. 동영상이 도는 동안에는 이것과 상관없이 감춘다.</summary>
    private bool _wanted = true;

    private bool _closed;

    /// <summary>지금 보일지 맞춘다.</summary>
    private void Apply()
    {
        if (_closed) return;
        Visibility = _wanted && !OverlayNotes.Held ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// 적어 둔 거리대로 자리를 잡는다. 아직 옮긴 적이 없으면 <b>그림 왼쪽</b>에 붙이고,
    /// 거기가 화면 밖이면 오른쪽으로 돌려 붙인다.
    /// </summary>
    private void Place()
    {
        if (double.IsNaN(_anchor.Left) || double.IsNaN(_anchor.Top)) return;

        double width = ActualWidth > 0 ? ActualWidth : 0;
        if (double.IsNaN(_dx))
        {
            if (width <= 0) return;   // 크기를 알고 나서 자리를 정한다(SizeChanged 가 다시 부른다)
            _dx = -(width + Gap);
            _dy = 0;
            if (_anchor.Left + _dx < SystemParameters.VirtualScreenLeft && !CdsHelper.Support.Local.Helpers.OffscreenTest.Enabled) _dx = _anchor.ActualWidth + Gap;
        }

        (Left, Top) = OverlayNotes.OnScreen(_anchor.Left + _dx, _anchor.Top + _dy, width, ActualHeight);
    }
}
