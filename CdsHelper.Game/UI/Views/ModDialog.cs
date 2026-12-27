using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CdsHelper.Game.Local.Settings;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 모드 창 — <b>원본에 없는 편의 기능</b>을 켜고 끈다.
/// </summary>
/// <remarks>
/// 개발 창에 섞여 있던 것 가운데 <b>놀 때 쓰는 것</b>만 따로 뽑아 왔다. 개발 창은 값을
/// 손으로 밀어 넣어 시험하는 데고, 여기는 판을 그대로 두고 보기를 거드는 데다.
///
/// 줄은 <b>왼쪽</b>에 늘어놓고, 커서를 올리거나 고른 줄의 설명이 <b>오른쪽</b>에 뜬다 —
/// 처음 보면 이름만으로는 무엇인지 알 수 없어 풍선말 대신 붙박이 설명 칸을 두었다.
/// </remarks>
public sealed class ModDialog : GameWindow
{
    /// <summary>모드 창이 만지는 것들.</summary>
    public sealed class Options
    {
        /// <summary>제독 컨디션(HP) 상자.</summary>

        /// <summary>미니맵 — 발견물 지도를 작게 잘라 배를 따라간다.</summary>
        public Func<bool> DiscoveryCountOn { get; init; } = () => false;
        public Action<bool> SetDiscoveryCount { get; init; } = _ => { };
        public Func<bool> MiniMapOn { get; init; } = () => false;
        public Action<bool> SetMiniMap { get; init; } = _ => { };
        public Func<double> MiniMapOpacity { get; init; } = () => 0.75;
        public Action<double> SetMiniMapOpacity { get; init; } = _ => { };

        /// <summary>바람·해류 화살표 — 원본에 없는 덧그림이다.</summary>
        public Func<bool> ArrowsOn { get; init; } = () => false;
        public Action<bool> SetArrows { get; init; } = _ => { };

        /// <summary>바다 입체 효과 — 원본에 없는 덧그림이다.</summary>
        public Func<bool> SeaOn { get; init; } = () => false;
        public Action<bool> SetSea { get; init; } = _ => { };
        public Func<double> SeaBrightness { get; init; } = () => 1.0;
        public Action<double> SetSeaBrightness { get; init; } = _ => { };

        /// <summary>고해상도 바다.</summary>
        public Func<bool> HiResSeaOn { get; init; } = () => false;
        public Action<bool> SetHiResSea { get; init; } = _ => { };
        public Func<double> SeaFlowAmount { get; init; } = () => 0.5;
        public Action<double> SetSeaFlowAmount { get; init; } = _ => { };

        /// <summary>뭍 세부 질감.</summary>
        /// <summary>대항해시대4 지도 그림 — 켜면 지금 연 지도에 곧바로 들인다.</summary>
        public Func<bool> Dk4MapArtOn { get; init; } = () => false;
        public Action<bool> SetDk4MapArt { get; init; } = _ => { };

        public Func<bool> LandDetailOn { get; init; } = () => false;
        public Action<bool> SetLandDetail { get; init; } = _ => { };

        /// <summary>도트 확대 필터.</summary>
        public Func<bool> PixelFilterOn { get; init; } = () => false;
        public Action<bool> SetPixelFilter { get; init; } = _ => { };

        /// <summary>배 항적 — 항적·그림자·출렁임.</summary>
        public Func<bool> ShipWakeOn { get; init; } = () => false;
        public Action<bool> SetShipWake { get; init; } = _ => { };

        /// <summary>부드러운 구름.</summary>
        public Func<bool> SmoothCloudsOn { get; init; } = () => true;
        public Action<bool> SetSmoothClouds { get; init; } = _ => { };

        /// <summary>「누적 캐릭터…」 창이 지금 게임과 잇는 손잡이(얼굴 · 앉은 사람 · 지운 뒤).</summary>
        public AccCharacterDialog.Hooks Cumulative { get; init; } = new();

        /// <summary>열자마자 찾기 칸에 넣을 말 — 화면 밖 시험(CDS_DIALOG=mod:…)이 쓴다.</summary>
        public string? StartQuery { get; init; }
    }

    /// <summary>줄 목록과 설명 칸의 너비.</summary>
    private const double ListWidth = 290, TipWidth = 520;

    /// <summary>탭 판의 둘레 — 판마다 같다.</summary>
    private static readonly Thickness PageMargin = new(12, 10, 8, 4);
    // 막대 줄 = 들여쓰기 18 + 이름 64 + 틈 18 + 막대 + 수치 48 — 목록 너비(250)를 넘으면 오른쪽 수치가 잘려 안 보인다
    private const double SliderWidth = 102;

    /// <summary>아무 줄에도 커서가 없을 때 설명 칸에 적는 글.</summary>
    private const string Greeting =
        "원본에 없는 기능을 켜고 끄는 창입니다.\n\n「편의성」은 손을 덜어 주는 것, 「정보」는 창이 얼마나 알려 줄지 고르는 것, 「오버레이」는 화면 위에 쪽지나 그림을 얹는 것, 「캐릭터」는 주인공을 만들고 부하를 거느리는 것, 「일반」은 게임 규칙·소리·진행·저장을 바꾸는 것, 「실험」은 아직 다듬는 중인 것입니다.\n\n왼쪽 줄에 커서를 올리면 여기에 설명이 뜹니다.";

    /// <summary>오른쪽 설명 칸의 이름 줄.</summary>
    private readonly TextBlock _tipName = new()
    {
        Foreground = GameUi.Text,
        FontWeight = FontWeights.Bold,
        FontSize = 15,
        Margin = new Thickness(0, 0, 0, 6),
        TextWrapping = TextWrapping.Wrap,
    };

    /// <summary>오른쪽 설명 칸의 본문.</summary>
    private readonly TextBlock _tipText = new()
    {
        Text = Greeting,
        Foreground = GameUi.Text,
        FontSize = 13,
        LineHeight = 20,
        TextWrapping = TextWrapping.Wrap,
    };

    /// <summary>
    /// 오른쪽 설명 칸의 그림들 — 글 밑에 차례로 붙는다. <c>asset/ui/tip/</c> 에 그 이름의 그림이 있을 때만 보인다.
    /// </summary>
    private readonly StackPanel _tipImages = new();

    /// <summary>설명 칸에 그 그림들을 건다. 이름이 없거나 파일이 없는 것은 건너뛴다.</summary>
    private void ShowTipImage(IReadOnlyList<string>? files)
    {
        _tipImages.Children.Clear();
        foreach (string file in files ?? [])
        {
            string path = System.IO.Path.Combine(AppContext.BaseDirectory, "asset", "ui", "tip", file);
            if (!System.IO.File.Exists(path)) continue;
            try
            {
                var picture = new System.Windows.Media.Imaging.BitmapImage();
                picture.BeginInit();
                picture.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                picture.UriSource = new Uri(path);
                picture.EndInit();
                picture.Freeze();
                _tipImages.Children.Add(new Image
                {
                    Source = picture,
                    Stretch = Stretch.Uniform,
                    StretchDirection = StretchDirection.DownOnly,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(0, 8, 0, 0),
                });
            }
            catch (Exception ex) when (ex is System.IO.IOException or NotSupportedException or UnauthorizedAccessException) { }
        }
    }

    private ModDialog(Options options)
    {
        Title = "모드";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = GameUi.Back;

        // 줄이 길어 두 탭으로 가른다 — 「편의성」은 손을 덜어 주는 것, 「정보」는 화면에 무언가를 더 보여 주는 것, 「일반」은 게임 규칙·소리·진행을 바꾸는 것.
        var rows = new StackPanel { Width = ListWidth, Margin = new Thickness(12, 10, 8, 4) };
        // 「권장」 — 오리지널 · 초보 · 중수 · 고수 가운데 하나를 고르면 다른 탭의 줄들이 그 묶음대로 켜지고 꺼진다. 맨 앞 탭이다.
        var preset = new StackPanel { Width = ListWidth, Margin = new Thickness(12, 10, 8, 4) };
        var general = new StackPanel { Width = ListWidth, Margin = new Thickness(12, 10, 8, 4) };
        // 「정보」 — 창이 얼마나 알려 주는지(정보 등급).
        var info = new StackPanel { Width = ListWidth, Margin = new Thickness(12, 10, 8, 4) };
        // 「오버레이」 — 지도 · 도시 화면 위에 쪽지나 덧그림으로 얹는 것(요청으로 「정보」에서 갈랐다).
        var overlay = new StackPanel { Width = ListWidth, Margin = new Thickness(12, 10, 8, 4) };
        // 「지도」 — 위에 「세계지도」 묶음(도시락 세계지도 창과 그 위에 더하는 것), 아래에 「미니맵」 묶음(미니맵과 그 위에 찍는 표식).
        var mini = new StackPanel { Width = ListWidth, Margin = new Thickness(12, 10, 8, 4) };
        // 「고해상도」 — 지도를 키웠을 때 얹는 덧그림(바다 입체 · 질감 · 필터 · 항적 · 구름).
        var hires = new StackPanel { Width = ListWidth, Margin = new Thickness(12, 10, 8, 4) };
        // 「UI」 — 창 모양 · 차림표 줄처럼 화면 꾸밈을 바꾸는 것.
        var ui = new StackPanel { Width = ListWidth, Margin = new Thickness(12, 10, 8, 4) };
        // 「추가 기능」 — 원본에 없는 창을 도시락 단추에 내는 것(여급 수첩 · 인물 이동).
        var extra = new StackPanel { Width = ListWidth, Margin = new Thickness(12, 10, 8, 4) };
        // 「캐릭터」 — 주인공을 만들 때와 부하를 거느릴 때의 것.
        var character = new StackPanel { Width = ListWidth, Margin = new Thickness(12, 10, 8, 4) };
        // 「발견물」 — 원본 274개에 더해 넣은 발견물.
        var discovery = new StackPanel { Width = ListWidth, Margin = new Thickness(12, 10, 8, 4) };
        // 「실험」 — 아직 다듬는 중인 덧그림. 모양이 바뀔 수 있다.
        var lab = new StackPanel { Width = ListWidth, Margin = new Thickness(12, 10, 8, 4) };


        // 미니맵 — D 로 여는 발견물 지도를 항해·뭍 이동 중에 오른쪽 아래에 작게 띄운다.
        // 배 속도 — 바다에서 걸음마다 잰 함대 속도를 쪽지로 띄운다.
        overlay.Children.Add(Toggle("배 속도", GameSettings.ShowShipSpeed, on => GameSettings.ShowShipSpeed = on,
            "원본에 없는 것입니다 — 바다에 있을 때 함대 속도(바람·돛·선원으로 걸음마다 잰 값)를 지도 위 쪽지로 띄웁니다. 뭍·도시에서는 안 뜹니다. 끌어 옮길 수 있습니다.",
            images: ["ship-speed.png"]));

        // 접근 함대 정보 — 다가간 함대의 초상화 · 국적 · 직업 · 함대 규모.
        overlay.Children.Add(Toggle("접근 함대 정보", GameSettings.FleetCard, on => GameSettings.FleetCard = on,
            "원본에 없는 것입니다 — 바다에서 다른 함대에 다가가 「우호적으로 접근한다 · 습격한다 · 떠난다」를 고를 때,"
            + " 그 위에 상대의 초상화와 국적 · 직업 · 함대 규모(척수) · 무력을 띄웁니다.",
            images: ["fleet-card.png"]));

        // 항해 일수 — 출항한 지 며칠인지 지도 왼쪽 위 동그라미에.
        overlay.Children.Add(Toggle("항해 일수", GameSettings.ShowSeaDays, on => GameSettings.ShowSeaDays = on,
            "원본에 없는 것입니다 — 항해 중 지도 왼쪽 위에 동그라미를 띄우고 그 안에 출항한 지 며칠이 됐는지 적습니다."
            + " 항구에 들면 0 으로 돌아갑니다. 뭍·도시에서는 안 뜹니다.", images: ["sea-days.png"]));

        // 빠른 메뉴 — 항해 화면 오른쪽 위 단추로 함대정보 · 실린 짐을 곧바로 연다(요청).
        overlay.Children.Add(Toggle("빠른 메뉴", GameSettings.SeaQuickMenu, on => GameSettings.SeaQuickMenu = on,
            "원본에 없는 것입니다 — 항해 중 지도 오른쪽 위에 ☰ 단추를 띄웁니다. 누르면 「함대정보」 · 「실린 짐」을 골라"
            + " 커맨드 창을 거치지 않고 곧바로 봅니다. 보는 동안 항해는 멈춥니다. 뭍·도시에서는 안 뜹니다."
            + " 단축키는 Ctrl+1 입니다(단축키 창에서 바꿉니다).", images: ["quick-menu.png"]));

        // 발견물 수 — 찾은 발견물이 전체 몇 개 가운데 몇 개인지 지도 왼쪽 아래에 띄운다.
        overlay.Children.Add(Toggle("발견물 수", options.DiscoveryCountOn(), options.SetDiscoveryCount,
            "원본에 없는 것입니다 — 도시에 들어가면 지금까지 찾은 발견물이 전체 몇 개 가운데 몇 개인지 도시 창 곁에 띄웁니다. 끌어 옮길 수 있습니다.", images: ["found-count.png"]));

        // 바람·해류 화살표 — 원본은 물결로만 흐름을 보인다. 개발 창에 있던 것을 여기로 옮겼다.
        overlay.Children.Add(Toggle("바람·해류 화살표", options.ArrowsOn(), options.SetArrows,
            "원본에 없는 덧그림입니다 — 바람과 해류의 방위를 지도 위에 화살표로 얹습니다."
            + " 위의 노란 화살표는 바람이 불어 가는 쪽, 아래의 하늘색 화살표는 해류가 흘러가는 쪽입니다. 셀수록 짙습니다.",
            images: ["flow-arrows.png"]));

        overlay.Children.Add(Toggle("자동항해 경로 표시", GameSettings.ShowAutoRoute, on => GameSettings.ShowAutoRoute = on,
            "자동항해 · 육지 자동이동을 할 때 갈 길을 지도 위에 선으로 그립니다. 끄면 선 없이 배만 움직입니다. 기본은 켜져 있습니다.", images: ["auto-route.png"]));

        // 항로 선 굵기 · 짙기 — 네비게이션 창의 막대와 같은 설정이다.
        {
            var widths = Enumerable.Range(0, (GameSettings.MaxAutoRouteWidth - GameSettings.MinAutoRouteWidth) / GameSettings.AutoRouteWidthStep + 1)
                                   .Select(i => GameSettings.MinAutoRouteWidth + i * GameSettings.AutoRouteWidthStep).ToList();
            overlay.Children.Add(Select("항로 굵기",
                [.. widths.Select(w => w == GameSettings.DefaultAutoRouteWidth ? $"{w}% (기본)" : $"{w}%")],
                Math.Max(0, widths.IndexOf(GameSettings.AutoRouteWidth)),
                i => GameSettings.AutoRouteWidth = widths[i],
                "자동항해 항로 선의 굵기입니다. 100% 가 기본 굵기입니다. 네비게이션 창에서도 바꿀 수 있습니다."));
            var opacities = Enumerable.Range(0, (GameSettings.MaxAutoRouteOpacity - GameSettings.MinAutoRouteOpacity) / GameSettings.AutoRouteOpacityStep + 1)
                                      .Select(i => GameSettings.MinAutoRouteOpacity + i * GameSettings.AutoRouteOpacityStep).ToList();
            overlay.Children.Add(Select("항로 짙기",
                [.. opacities.Select(o => o == GameSettings.DefaultAutoRouteOpacity ? $"{o}% (기본)" : $"{o}%")],
                Math.Max(0, opacities.IndexOf(GameSettings.AutoRouteOpacity)),
                i => GameSettings.AutoRouteOpacity = opacities[i],
                "자동항해 항로 선이 얼마나 짙은지입니다. 100% 가 불투명이고, 낮출수록 선 밑의 바다가 비칩니다. 네비게이션 창에서도 바꿀 수 있습니다."));
        }

        // 발견물 지도 — 커맨드 「정보」 줄과 단축키를 함께 여닫는다. 원본 항해지도는 표식을 안 찍는다.
        // 글자 크기 — 게임 띠의 글자와 띠 높이를 함께 키운다(요청). 띠는 늘리지 않고 가운데 줄을 되풀이해 높인다.
        ui.Children.Add(Select("글자 크기",
            [.. GameSettings.TextScaleChoices.Select(p => p == 100 ? "100% (원본)" : $"{p}%")],
            Math.Max(0, Array.IndexOf(GameSettings.TextScaleChoices, GameSettings.TextScale)),
            i => { GameSettings.TextScale = GameSettings.TextScaleChoices[i]; GameUi.NotifyTextZoom(); },
            "메뉴 줄 · 단추 · 화면 위 상태 띠의 게임 글자를 키웁니다. 띠도 테두리 무늬는 그대로 두고 그만큼 높아집니다."
            + " 원본 도트 글자를 매끈하게 키워 찍습니다. 단추와 상태 띠는 바로 바뀌고, 창 크기 · 제목 줄은 창을 다시 열면 맞춰집니다."));
        ui.Children.Add(Toggle("발견물 지도", GameSettings.ShowDiscoveryMapMenu,
            on => GameSettings.ShowDiscoveryMapMenu = on,
            "처음 하시는 분께 추천합니다. 세계지도 위에 발견물과 도시가 어디 있는지 한눈에 보여 주는 창입니다."
            + " 원본 항해지도는 지나간 바다만 밝혀 줄 뿐 표식이 없어서, 힌트를 듣고도 어디로 가야 할지 막막하기 쉽습니다.\n\n"
            + "여는 법 — 커맨드 「정보」의 「발견물 지도」, 또는 D 키(단축키 창에서 바꿀 수 있습니다).\n\n"
            + "보는 법\n"
            + " · 회색 점: 아직 못 찾은 발견물\n"
            + " · 빨간 점: 이미 찾은 발견물\n"
            + " · 파란 점: 지금 내 함대\n"
            + " · 주황 점: 도시(「도」가 붙으면 도서관이 있는 도시)\n\n"
            + "쓰는 법\n"
            + " · 휠로 키우고 줄이고, 끌어서 옮깁니다.\n"
            + " · 아래 단추로 발견물 · 도시 · 격자(경도 · 위도) · 풍향 · 해류를 켜고 끕니다.\n"
            + " · Shift 를 누른 채 오른쪽 단추로 누르면 그 자리까지 자동항해합니다.\n"
            + " · 육지에서는 「실험」 탭의 「뭍 자동이동」을 켜 두면 발견물 점을 오른쪽 단추로 눌러 걸어갑니다.\n\n"
            + "이렇게 써 보세요 — 회색 점이 몰린 곳을 다음 목적지로 잡고, 격자를 켜서 힌트의 경도 · 위도와 맞춰 봅니다."
            + " 스스로 찾는 재미를 아끼고 싶으면 아래 단추에서 「발견물」만 꺼 두고 도시 · 풍향 · 해류 지도로만 쓰셔도 됩니다.\n\n"
            + "끄면 햄버거 줄도 단축키도 안 먹습니다.",
            images: ["discovery-map.png"]));

        // 발견물 지도의 내 자리(파란 점) 크기 — 잘 안 보인다는 말이 있어 키울 수 있게 한다.
        ui.Children.Add(Select("발견물 지도 내 자리 크기",
            [.. GameSettings.DiscoveryMapShipScales.Select((s, i) =>
                i == GameSettings.DefaultDiscoveryMapShipScale ? $"x{s} (기본)" : $"x{s}")],
            GameSettings.DiscoveryMapShipScale,
            i => GameSettings.DiscoveryMapShipScale = i,
            "발견물 지도에 찍히는 내 함대 자리(파란 점)의 크기입니다. 다음에 발견물 지도를 열 때부터 듭니다."));

        // 여급 수첩 — 낯을 튼 여급과 궁합을 모아 본다. 원본에는 없는 창이다.
        extra.Children.Add(Toggle("여급 수첩", GameSettings.ShowBarmaidBookMenu,
            on => GameSettings.ShowBarmaidBookMenu = on,
            "제목 줄 왼쪽 위 도시락 단추(점 아홉, 햄버거 왼쪽)에 「여급 수첩」을 냅니다. 낯을 튼 여급의 친밀도와 궁합을 모아 봅니다."
            + " 여급 수첩 · 인물 이동을 다 끄면 도시락 단추도 사라집니다."));

        // 인물 이동 — 누가 어느 도시로 가고 있는지 늘어놓는 창.
        extra.Children.Add(Toggle("인물 이동", GameSettings.ShowPersonMoveMenu,
            on => GameSettings.ShowPersonMoveMenu = on,
            "제목 줄 왼쪽 위 도시락 단추(점 아홉, 햄버거 왼쪽)에 「인물 이동」을 냅니다. 인물이 어느 도시로 가고 있는지 늘어놓습니다."));

        // 세계지도 — 게임 옆에 띄워 두는 보조 지도(버그 리포트 #30). 발견물 지도처럼 원본보다 많이 보여 준다.
        // 「추가 기능」에 있던 것을 「지도」 탭 「세계지도」 묶음으로 옮겼다(요청).
        mini.Children.Add(GroupHead("세계지도"));
        mini.Children.Add(Toggle("세계지도", GameSettings.ShowLiveMapMenu,
            on => GameSettings.ShowLiveMapMenu = on,
            "제목 줄 왼쪽 위 도시락 단추(점 아홉, 햄버거 왼쪽)에 「세계지도」를 냅니다."
            + " 게임 옆에 띄워 두는 지도 창으로, 띄워 둔 채 항해해도 게임이 멈추지 않고 내 배를 따라갑니다."
            + " 바탕은 게임 지도와 양피지 가운데 고르고, 지나온 뱃길 · 마우스를 올린 칸의 좌표 · 바다/육지 · 가까운 도시를 보여 줍니다."
            + " 발견물 표시도 켤 수 있습니다."));
        // 도서관 책 보기 — 세계지도 도시 오른쪽 단추 메뉴에 「도서관」(요청).
        var libraryBox = Toggle("도서관 책 보기", GameSettings.LiveMapLibrary,
            on => GameSettings.LiveMapLibrary = on,
            "원본에 없는 것입니다 — 세계지도 창에서 도서관이 있는 도시(「도」가 붙은 점)를 오른쪽 단추로 누르면 「도서관」 줄이 생깁니다."
            + " 고르면 그 도시 도서관에 놓인 책과, 책마다 실린 힌트(갈래 · 등급 · 알아듣는 조건 · 힌트 글)를 보여 줍니다."
            + " 아직 서가에 안 나온 책은 나오는 해를 붙여 회색으로 늘어놓습니다. 위의 「세계지도」를 켜야 쓸 수 있습니다.");
        libraryBox.Margin = new Thickness(18, 8, 0, 2);
        mini.Children.Add(libraryBox);
        mini.Children.Add(GroupHead("미니맵"));
        mini.Children.Add(MiniMapControls(options));
        mini.Children.Add(Toggle("찾은 발견물", GameSettings.MiniMapFound, on => GameSettings.MiniMapFound = on,
            "미니맵에 찾은 발견물을 빨간 점으로 찍습니다."));
        mini.Children.Add(Toggle("못 찾은 발견물", GameSettings.MiniMapYet, on => GameSettings.MiniMapYet = on,
            "미니맵에 아직 못 찾은 발견물을 회색 점으로 찍습니다."));
        mini.Children.Add(Toggle("도시", GameSettings.MiniMapCities, on => GameSettings.MiniMapCities = on,
            "미니맵에 지금 아는 도시를 주황 점으로 찍습니다."));
        mini.Children.Add(Toggle("풍향", GameSettings.MiniMapWind, on => GameSettings.MiniMapWind = on,
            "미니맵에 풍향 화살표를 깝니다. 미니맵 오른쪽 위 「풍」 단추와 같습니다."));
        mini.Children.Add(Toggle("해류", GameSettings.MiniMapCurrent, on => GameSettings.MiniMapCurrent = on,
            "미니맵에 해류 화살표를 깝니다. 미니맵 오른쪽 위 「류」 단추와 같습니다."));

        // 애드온은 아직 만드는 중이라 개발 창 「애드온」 탭에서만 켠다(DevDialog).

        // Ctrl+클릭 배 놓기 — 지도를 찍은 자리로 배가 뛴다. 켠 채로 시작한다.
        rows.Children.Add(Toggle("Ctrl+클릭 배 놓기", GameSettings.PlaceShipByCtrlClick,
            on => GameSettings.PlaceShipByCtrlClick = on,
            "Ctrl 을 짚고 지도를 찍으면 배를 그 자리에 놓습니다. 끄면 여느 클릭처럼 닻만 오르내립니다."));

        // 마우스 따라 고르기 — 차림표 · 예/아니오의 초점이 커서를 따라온다. 키보드로 고르는 데 방해가 되어 꺼 둔다.
        rows.Children.Add(Toggle("마우스 따라 고르기", GameSettings.MenuFollowsMouse,
            on => GameSettings.MenuFollowsMouse = on,
            "메뉴 · 예/아니오에서 마우스 커서를 올린 항목으로 선택이 옮겨 갑니다. 끄면 방향키로만 옮기고, 마우스는 누를 때만 씁니다."));

        // 계약 진행 보기 — 단축키로 여는 창(요청). 늘 떠 있는 쪽지였다가 불편해 바꿨다.
        discovery.Children.Add(Toggle("계약 진행 보기", GameSettings.ShowQuestHelper,
            on => GameSettings.ShowQuestHelper = on,
            "Q 를 누르면 어느 후원자와 어떤 계약을 맺었는지, 기한이 며칠 남았는지, 술집에서 「정보를 듣는다」로"
            + " 무슨 이야기를 들었는지 창으로 보여 줍니다. 도시 · 바다 · 육지에서 모두 열 수 있고, 다시 누르면 닫힙니다. 켜 두면 지도 왼쪽 아래에 「계약 (Q)」 단추가 떠, 눌러서도 엽니다."
            + " 글쇠는 단축키 창에서 바꿉니다.",
            images: ["quest-button.png", "quest-helper.png"]));

        // 읽을 책 — 도서관에 지금 읽으면 힌트를 얻는 책(파란 책)이 있으면 도시 그림에 알린다(요청).
        overlay.Children.Add(Toggle("읽을 책 표시", GameSettings.ShowBookMark,
            on => GameSettings.ShowBookMark = on,
            "도서관에 지금 읽으면 새 힌트를 얻는 책(파란 책)이 있으면, 도시 그림의 도서관 왼쪽 위에 빨간 점을 띄웁니다. 다 읽으면 사라집니다.", images: ["book-mark.png"]));

        // 계약 힌트 — 기능·언어 쪽지 위에 현재 계약의 힌트 이름을 띄운다.
        overlay.Children.Add(Toggle("현재 계약 힌트", GameSettings.ShowContractHintOverlay,
            on => GameSettings.ShowContractHintOverlay = on,
            "도시에 들어가면 현재 계약을 맺은 힌트 이름을 기능·언어 쪽지 위에 띄웁니다.", images: ["contract-hint.png"]));

        overlay.Children.Add(Toggle("현재 함대 선박 이름", GameSettings.ShowFleetOverlay,
            on => GameSettings.ShowFleetOverlay = on,
            "도시에 들어가면 현재 함대의 선박 이름과 선체를 도시 창 옆에 띄웁니다.", images: ["fleet-names.png"]));

        overlay.Children.Add(Toggle("현재 힌트 목록", GameSettings.ShowHintOverlay,
            on => GameSettings.ShowHintOverlay = on,
            "현재 남아 있는 힌트를 최대 10개까지 함대 선박 이름 아래에 띄웁니다.", images: ["hint-list.png"]));

        // 기능·언어 — 켜 두면 도시에 들어갈 때 도시 그림 왼쪽에 쪽지로 뜬다.
        overlay.Children.Add(Toggle("기능·언어", GameSettings.ShowSkillOverlay,
            on => GameSettings.ShowSkillOverlay = on,
            "도시에 들어가면 제독과 부하 넷의 기능·언어를 도시 그림 왼쪽에 띄웁니다. 끌어 옮기면 그 자리를 기억합니다.", images: ["skills.png"]));

        // 자동 도망 — 조우의 고르기 창을 건너뛰고 「도망」을 고른다.
        rows.Children.Add(Toggle("자동 도망", GameSettings.AutoFlee,
            on => GameSettings.AutoFlee = on,
            "원본에 없는 것입니다 — 바다에서 해적·이슬람 함대·추격대와 부딪치거나 뭍에서 적 무리를 만나면"
            + " 고르기 창 없이 「도망」을 고릅니다. 짐승·독충은 그대로 묻습니다."
            + " 도망 성공 여부는 원본 그대로 굴리므로 실패하면 싸움이 이어집니다."));

        // 다른 배 지나치기 — 사람 배에 두 칸 안으로 붙을 때마다 「배가 보입니다」를 묻는 것을 건너뛴다(요청).
        rows.Children.Add(Toggle("다른 배 지나치기", GameSettings.PassShips,
            on => GameSettings.PassShips = on,
            "원본에 없는 것입니다 — 바다에서 다른 함대에 가까이 가도 「배가 보입니다. 가까이 가 보겠습니까?」를 묻지 않고"
            + " 그대로 지나칩니다. 쫓아온 해적(모드 「해적 추격」)과 해적 · 이슬람 함대의 습격은 그대로 일어납니다."));

        // 자동 보급 — 출항할 때 물·식량을 10일분까지, 또는 실을 수 있는 데까지.
        rows.Children.Add(AutoSupplyControls());

        // 선원 자동 모집 — 출항할 때 최저 승원 수까지.
        rows.Children.Add(Toggle("선원 자동 모집", GameSettings.AutoCrew,
            on => GameSettings.AutoCrew = on,
            "원본에 없는 것입니다 — 항구에서 「출항」을 누를 때 선원이 함대의 최저 승원 수보다 적으면 그만큼 저절로 모집합니다."
            + " 값은 선원 모집과 같고(명성이 높을수록 쌉니다), 소지금이 모자라면 낼 수 있는 만큼만 모집합니다."
            + " 정원은 넘기지 않습니다. 모집한 것은 아래 띠로 알립니다."));

        // 배 빌림 묻기 — 원본은 배가 있으면 계약 자리에서 늘 묻는다(0x00410724).
        rows.Children.Add(Toggle("배 빌림 묻기", GameSettings.AskLendShips,
            on => GameSettings.AskLendShips = on,
            "계약을 맺을 때 내 배가 한 척이라도 있으면 후원자가 「배를 빌리겠습니까?」를 묻습니다(원본 그대로)."
            + " 끄면 묻지 않고 안 빌린 것으로 넘어갑니다 — 배를 이미 갖추고 있어 물음이 성가실 때 씁니다.",
            images: ["lend-ships-1.png", "lend-ships-2.png"]));

        // 리디바탕 글꼴 — 윈도 글꼴로 찍는 창 글씨를 리디바탕으로. 「폰트」 탭을 없애고 「UI」로 옮겼다(요청).
        // 리디바탕은 한글 글꼴이라 일본어에서는 줄을 안 낸다.
        if (UiFont.Supported) ui.Children.Add(Toggle("리디바탕 글꼴", GameSettings.RidiFont,
            on => { GameSettings.RidiFont = on; UiFont.Refresh(); },
            "원본에 없는 것입니다 — 게임 비트맵 글꼴이 아니라 윈도 글꼴로 찍는 글씨(이 모드 창, 향상된 힌트 보기, 교역소 숫자 따위)를"
            + " 리디바탕(명조)으로 바꿉니다. 게임 비트맵 글씨는 그대로입니다. 켜고 끄면 떠 있는 창에도 곧바로 듭니다."
            + " 리디바탕은 리디주식회사가 SIL OFL 1.1 로 낸 글꼴입니다."));

        // 향상된 힌트 보기 — 취득 힌트 일람을 모드 창처럼 목록 · 설명 두 칸으로.
        ui.Children.Add(Toggle("향상된 힌트 보기", GameSettings.HintBrowser,
            on => GameSettings.HintBrowser = on,
            "원본과 다릅니다 — 취득 힌트 일람을 왼쪽에 목록, 오른쪽에 설명으로 나란히 띄웁니다."
            + " 줄을 누르면(↑↓ 글쇠도) 곧바로 그 힌트의 이야기가 오른쪽에 나옵니다(정보 등급 「일반」이면 등급 · 자금 · 기한도). 이야기 아래에는 지금 그 힌트를 후원해 줄 만한 사람의 얼굴이 가까운 순으로 나옵니다."
            + " 끄면 원본처럼 고르고 결정을 눌러야 파란 판이 뜹니다.",
            images: ["hint-browser.png"]));

        // 향상된 후원자 정보 — 스폰서 일람 줄에 얼굴 · 취향 · 권력 · 친밀도.
        ui.Children.Add(Toggle("향상된 후원자 정보", GameSettings.PatronListEnhanced,
            on => GameSettings.PatronListEnhanced = on,
            "원본과 다릅니다 — 「후원자 정보」의 스폰서 일람 줄마다 얼굴, 좋아하는 발견물 갈래(지리 · 역사 · 보물 …),"
            + " 권력과 친밀도를 함께 보입니다. 원본은 이름만 늘어놓아 한 사람씩 열어 봐야 알 수 있습니다."
            + " 어느 후원자에게 어떤 발견물을 가져가면 좋을지, 누구와 친한지 한눈에 고를 수 있습니다."
            + " 끄면 원본처럼 이름만 나옵니다.",
            images: ["patron-list.png"]));

        // 향상된 연표 — 자택 연표에 도시 공략 줄을 더한다. 파워업키트가 켠다.
        ui.Children.Add(Toggle("향상된 연표", GameSettings.EnhancedChronicle,
            on => GameSettings.EnhancedChronicle = on,
            "원본에 없는 것입니다 — 자택의 「연표를 본다」에 도시 공략 기록을 더합니다."
            + " 제독과 선대가 공략한 도시, 누적 캐릭터가 공략한 도시, 역사 항해자가 공략한 도시(포르투갈의 인도 · 아프리카 해안 공략 따위)가 날짜 차례로 함께 나옵니다."
            + " 지금 제독의 기록은 검은 글씨, 다른 사람의 기록은 붉은 글씨입니다. 이 옵션이 생기기 전의 기록은 제독의 공략만 남아 있습니다."));

        // 정보 제공 등급 — 기본(원본) · 일반 · 상세.
        info.Children.Add(Select("정보 등급", ["기본 (원본)", "일반", "상세"],
            GameSettings.InfoLevel,
            i => GameSettings.InfoLevel = i,
            "창이 원본보다 얼마나 더 알려 주는지 고릅니다. 「기본」은 원본만큼만 보입니다."
            + " 「일반」은 게임 안에서 알 수 있는 값을 한 단계 더 보입니다 — 향상된 힌트 보기의 등급 · 자금 · 기한이 이것입니다."
            + " 「상세」는 원본이 감춰 둔 값까지 보입니다 — 도서관 책등 이름표에 읽는 데 필요한 언어 · 기능이 붙고, 후원자 정보에 재임 기간 · 안목 · 인심 · 재력 · 필요 명성 · 언어 따위가 나옵니다."
            + " 등급을 올리면 스스로 알아내는 재미가 줄 수 있어, 올릴 때 한 번 물어봅니다. 가급적 「기본」으로 즐기시길 권합니다.",
            // 올릴 때만 묻는다 — 내리는 것은 그냥 된다.
            allow: (from, to) => to <= from || ConfirmDialog.Ask(this,
                $"정보 등급을 「{(to == 1 ? "일반" : "상세")}」로 올리면 원본이 감춰 둔 값이 보여 게임의 재미를 해칠 수 있습니다."
                + " 가급적 「기본」으로 두고 즐기시길 권합니다. 그래도 올리시겠습니까?", "정보 등급")));

        // 향상된 아이템 이미지 — 덧붙인 그림으로 보인다.
        // 대항해시대2 스타일 대화창 · 인물정보는 아직 만드는 중이라 개발 창 「대항2」 탭에서만 켠다.

        ui.Children.Add(Toggle("향상된 아이템 이미지", GameSettings.EnhancedItemArt,
            on => GameSettings.EnhancedItemArt = on,
            "원본과 다릅니다 — 몇몇 아이템을 새로 그린 그림으로 보입니다(지금은 사자의 서). 끄면 원본 그림입니다."
            + " 원본은 사자의 서가 지중해의 유혹어와 같은 책 그림을 나눠 씁니다."));

        // 향상된 인물정보 목록 — 같은 목록을 리디바탕 글씨의 전용 창으로.
        ui.Children.Add(Toggle("향상된 인물정보 목록", GameSettings.PersonInfoEnhanced,
            on => GameSettings.PersonInfoEnhanced = on,
            "원본과 다릅니다 — 「인물정보」에서 누구를 볼지 고르는 창을 리디바탕 글씨의 목록으로 띄웁니다."
            + " 줄마다 초상화, 지닌 기능과 언어(그 자리에서 안 쓰이는 것은 흐리게), 오른쪽에 자리가 나오고,"
            + " 줄을 고르면 오른쪽에 맡은 기능의 효과가 펼쳐집니다. 결정(또는 두 번 누르기)으로 인물정보 판을 엽니다."
            + " 끄면 원본처럼 자리 이름(플레이어 · 부관 …)만 늘어놓습니다."));

        // 게임 로드 창 폰트 — 세이브 고르기를 리디바탕 표로. 「폰트」 탭에 있다가 「실험」으로 옮겼다.
        lab.Children.Add(Toggle("게임 로드 창 폰트", GameSettings.RidiLoadList, on => GameSettings.RidiLoadList = on,
            "원본과 다릅니다 — 「게임 로드」 · CONTINUE 의 세이브 고르기 창을 리디바탕 글씨의 표로 띄웁니다."
            + " 캐릭터 · 도시 · 저장한 시각 · 발견물이 칸마다 나뉘어 이름이 길어도 줄이 안 어긋납니다. 두 번 누르면 곧바로 불러옵니다."
            + " 끄면 원본처럼 게임 글꼴로 띄웁니다."));

        // 아이템 창 — 소지품일람 줄마다 그림과 효과.
        ui.Children.Add(Toggle("아이템 창 개선", GameSettings.ItemListPictures,
            on => GameSettings.ItemListPictures = on,
            "원본과 다릅니다 — 소지품일람의 줄마다 스폰서 일람처럼 왼쪽에 아이템 그림을 내고, 이름 밑에"
            + " 갈래와 효과(무기 · 방어구), 「장비중」을 적습니다. 끄면 원본처럼 이름만 늘어놓습니다.",
            images: ["item-list.png"]));

        // 자금 증가 기본 — 스폰서 제안에서 고르기 없이 자금 증가.
        rows.Children.Add(Toggle("자금 증가 기본", GameSettings.AutoFundRaise, on => GameSettings.AutoFundRaise = on,
            "원본에 없는 것입니다 — 스폰서가 자금과 기간을 내놓고 「어떤가」 하면 「승낙한다 / 교섭한다」를 묻지 않고"
            + " 곧바로 자금 증가(자금 x1.3, 기간 절반)를 고릅니다. 스폰서 재력이 모자라거나 기간이 1년이라 원본대로면"
            + " 「탐욕스러운 놈!」 하고 쫓겨날 판이면, 대신 제안 그대로 승낙합니다."));

        // 미니게임 통과 — 발견물 사건의 미니게임을 건너뛰고 이긴 것으로 친다.
        rows.Children.Add(Toggle("미니게임 통과", GameSettings.SkipMinigames, on => GameSettings.SkipMinigames = on,
            "원본에 없는 것입니다 — 발견물을 찾을 때 나오는 미니게임(성배 퍼즐 · 스핑크스 퀴즈 · 미궁 · 낚시 · 큐브 퍼즐 ·"
            + " 천칭 퍼즐 · 발라몬의 탑)을 하지 않고 이긴 것으로 칩니다. 실패해서 게임오버가 나는 일도 없습니다."
            + " 메뉴의 「MINI GAME」에서 따로 하는 판은 그대로 할 수 있습니다."));

        // 발견물 지도 순간이동 — 오른쪽 단추로 짚은 바다로 함대를 옮긴다.
        lab.Children.Add(Toggle("발견물 지도 순간이동", GameSettings.DiscoveryMapWarp, on => GameSettings.DiscoveryMapWarp = on,
            "원본에 없는 것입니다 — 발견물 지도에서 오른쪽 단추로 짚은 자리로 함대를 바로 옮깁니다(닻을 내린 채)."
            + " 육지를 짚으면 가까운 바다로 옮기고, 가까이에 바다가 없으면 옮기지 않습니다."
            + " 배를 타고 있을 때만 되고 도시 안이나 육지에 올라 있을 때는 안 됩니다. Shift+오른쪽 단추 자동항해는 이 줄과 상관없습니다."));

        // 휠 확대 — 지도를 마우스 휠로 키우고 줄인다. 원본에 없어 꺼 둔다.
        rows.Children.Add(Toggle("캐릭터 작성 기억", GameSettings.KeepCharacterDraft,
            on => GameSettings.KeepCharacterDraft = on,
            "원본에 없는 것입니다 — 새 캐릭터를 만들 때 지난번에 적은 이름 · 연령 · 생일 · 혈액형 · 국적 · 얼굴을 채워 줍니다(세 시간 안)."));

        rows.Children.Add(Toggle("휠 확대", GameSettings.WheelZoom, on => GameSettings.WheelZoom = on,
            "원본에 없는 것입니다 — 항해 · 뭍 지도에서 마우스 휠을 굴리면 커서 자리를 두고 지도를 키우고 줄입니다."
            + " 끄면(기본) 휠을 굴려도 지도가 그대로입니다. 발견물 지도 창의 휠 확대는 이와 상관없이 늘 됩니다."));

        // 중량 없음 — 보급품 · 교역품 무게로 막지 않는다.
        rows.Children.Add(Toggle("중량 없음", GameSettings.NoWeight, on => GameSettings.NoWeight = on,
            "원본과 다릅니다 — 보급품(물 · 식량 · 자재 · 탄약)과 교역품의 무게를 따지지 않습니다."
            + " 교역소 · 보급 · 전리품 · 약탈에서 「중량을 초과하고 있습니다」로 막히지 않고, 짐 덜기 창도 무게 때문에는 안 뜹니다."
            + " 용량(통 수)과 대포 수 한도는 그대로입니다."));

        // 소지금 상한 100배 — 백만 닢 대신 일억 닢에서 자른다.
        rows.Children.Add(Toggle("소지금 상한 100배", GameSettings.RichCap, on => GameSettings.RichCap = on,
            "원본과 다릅니다 — 소지금과 저금의 상한이 1,000,000닢에서 100,000,000닢으로 늘어납니다."
            + " 끄면 원본대로 백만 닢에서 잘립니다 — 백만 닢이 넘는 돈을 가진 채 끄면 그 돈이 백만 닢으로 줄어들 수 있습니다."));

        // 장기 휴양 120개월 — 자택에서 한 번에 열 해까지 쉰다.
        rows.Children.Add(Toggle("장기 휴양 120개월", GameSettings.LongRest, on => GameSettings.LongRest = on,
            "원본과 다릅니다 — 자택의 「장기 휴양」에서 고를 수 있는 달수가 12개월에서 120개월로 늘어납니다."
            + " 쉬는 동안 그만큼 날짜가 흐릅니다."));

        // 편리한 인벤토리 — 소지품 창에서 바로 보관 · 판매.
        rows.Children.Add(Toggle("편리한 인벤토리", GameSettings.HandyInventory, on => GameSettings.HandyInventory = on,
            "원본에 없는 것입니다 — 소지품 정보 창에 「보관함」 · 「판매」 단추가 붙습니다."
            + " 고른 아이템을 자택에 가지 않고 바로 자택 보관함으로 보내거나, 시장에 가지 않고 바로 팝니다."
            + " 판 값은 시장 매각과 같습니다(아이템 매각가 x 지금 도시 시세, 바다 위면 시세 100)."));

        // 편리한 보관함 — 자택 보관 창에서 줄을 누르면 곧바로 옮긴다.
        rows.Children.Add(Toggle("편리한 보관함", GameSettings.QuickStorage, on => GameSettings.QuickStorage = on,
            "원본에 없는 것입니다 — 자택 「보관」 창에서 소지 아이템을 누르면 곧바로 보관함으로, 보관 아이템을 누르면 곧바로 소지품으로 옮깁니다."
            + " 반대쪽의 첫 빈 칸으로 들어가고, 빈 칸이 없으면 알려 줍니다."
            + " 끄면 원본처럼 양쪽에서 한 칸씩 고르고 「교환」을 눌러야 합니다(켜도 「교환」은 그대로 쓸 수 있습니다)."));

        // 적하 시세 순위 — 실은 교역품이 어디서 비싸게 팔리는지.
        rows.Children.Add(Toggle("적하 시세 순위", GameSettings.CargoPriceRank, on => GameSettings.CargoPriceRank = on,
            "원본에 없는 것입니다 — 함대정보 「짐」 판의 교역품일람에서 교역품을 누르면, 그 교역품을 비싸게 팔 수 있는 도시를"
            + " 순위로 보여 줍니다(단가와 전부 팔았을 때의 값). 아는 도시 가운데 교역소가 있는 곳의 지금 시세로 셈합니다."
            + " 원래 뜨던 교역품 창은 순위 창의 「교역품 정보」 단추로 엽니다."));

        // 스핑크스 퀴즈 도우미 — 개발도구에 있던 계산기를 게임 안으로 옮겼다.
        rows.Children.Add(Toggle("스핑크스 퀴즈 도우미", GameSettings.SphinxHelper,
            on => GameSettings.SphinxHelper = on,
            "원본에 없는 것입니다 — 스핑크스 퀴즈에서 고르는 창의 정답 줄에 「← 답」을 붙입니다."
            + " 셈 문제의 답은 늘 다리 넷 달린 괴물의 수입니다."));

        // 아무 자리나 통역 — 부관 · 통역 말고 항해사 · 측량사도 말을 옮긴다.
        rows.Children.Add(Toggle("아무 자리나 통역", GameSettings.AnySeatInterprets, on => GameSettings.AnySeatInterprets = on,
            "원본에 없는 것입니다 — 원본은 부관과 통역만 말을 옮겨 줍니다. 켜면 항해사 · 측량사까지 부하 가운데 그 말을 가장 잘하는 사람이"
            + " 통역해 주고, 교역소 흥정 · 후원자 · 항구 소문 · 해상 교섭처럼 말이 통해야 하는 곳도 그 사람 실력으로 봅니다."));

        // 추가 발견물 — 원본 274개 뒤에 더해 넣은 것(돌묵상어 따위)과 그 힌트.
        discovery.Children.Add(Toggle("추가 발견물", GameSettings.ExtraDiscoveries,
            on => GameSettings.ExtraDiscoveries = on,
            "원본에 없는 것입니다 — 원본 발견물 274개에 더해 넣은 발견물(돌묵상어 등)이 지도에 나오고,"
            + " 그 힌트가 도서관의 책에 실려 후원자와 계약할 수 있습니다."
            + " 끄면 더해 넣은 발견물과 힌트가 나오지 않습니다. 이미 찾은 것은 기록에 남습니다."));

        // 추가 퀘스트 — 사람이 지은 퀘스트(백동수편 같은 모드의 퀘스트처럼 단계마다 조건 · 대사 · 보상 · 기한).
        // 아직 감춰 둔다(UserQuests.Released) — 릴리즈에 안 나간다.
        if (Local.Helpers.UserQuests.Released)
        discovery.Children.Add(Toggle("추가 퀘스트", GameSettings.ExtraQuests,
            on => GameSettings.ExtraQuests = on,
            "원본에 없는 것입니다 — 「추가 퀘스트」 창에서 짓거나 클라우드에서 받은 퀘스트가 게임에서 일어납니다."
            + " 퀘스트는 단계마다 어느 도시 · 건물에 들거나 바다로 나서면 대사와 보상이 나오고 다음 단계로 넘어가며, 기한을 넘기면 실패합니다."
            + " 끄면 퀘스트가 일어나지 않습니다. 진행은 세이브에 남아 다시 켜면 이어집니다."));

        // 자동저장 — 원본에 없다. 손으로 적는 자리(SAVEDATA.CDS)는 안 건드리고 따로 적는다.
        var autoSave = Toggle("도시 자동저장", GameSettings.AutoSaveOnPort,
            on => GameSettings.AutoSaveOnPort = on,
            "원본에 없는 것입니다 — 도시에 들어설 때마다 자동저장 파일(AUTOSAVE.CDS)에 적습니다."
            + " 배로 입항하든 뭍으로 성문을 지나든 마찬가지라, 항구가 없는 내륙 마을에서도 적힙니다."
            + " 손으로 적어 둔 세이브(SAVEDATA.CDS)는 건드리지 않습니다."
            + " 첫 화면의 「CONTINUE」가 이 파일을 엽니다. 하드코어 주인공은 자동저장하지 않습니다.");
        // 하드코어 주인공으로 하는 동안은 자동저장을 안 하므로 줄을 흐리게 둔다(켜 둔 값은 그대로).
        if (Engine.HardcoreRules.Current?.Invoke() is { Hardcore: true }) autoSave.IsEnabled = false;
        general.Children.Add(autoSave);

        // 세이브 칸 고르기 — 저장할 때 열 칸 가운데 적을 칸을 고른다(요청).
        general.Children.Add(Toggle("세이브 칸 고르기", GameSettings.SaveSlotPick,
            on => GameSettings.SaveSlotPick = on,
            "원본에 없는 것입니다 — 저장할 때 1~10번 칸 가운데 적을 칸을 고릅니다. 찬 칸을 고르면 겹쳐 쓸지 한 번 더 묻습니다."
            + " 고른 칸은 오래돼도 지워지지 않아, 중요한 이벤트 앞을 남겨 두고 나중에 「로드」로 다시 볼 수 있습니다."
            + " 끄면 예전처럼 저장할 때마다 새 칸에 적고, 10개를 넘으면 가장 오래된 것부터 지웁니다."));

        // 커스텀 BGM — 등록한 곡으로 갈아 끼운다. 곡 등록 창은 햄버거에 있던 것을 이 줄 밑 단추로 옮겼다.
        general.Children.Add(CustomBgmControls());
        general.Children.Add(CustomSfxControls());

        // 볼륨 믹서 음량 기억 — 늘 켜 두었더니 몇몇 환경에서 소리가 끊긴다는 제보가 와(v1.2.8) 모드로 뺐다.
        general.Children.Add(Toggle("볼륨 믹서 음량 기억", GameSettings.KeepMixerVolume,
            on => GameSettings.KeepMixerVolume = on,
            "Windows 볼륨 믹서에서 맞춘 게임 음량을 기억해 두었다가 다음에 켤 때 되돌립니다."
            + " 볼륨 믹서로 게임 음량을 따로 줄여 두는 분만 켜세요 — 일부 환경에서 배경음악 · 효과음이 끊길 수 있습니다."
            + " 게임을 다시 켜야 적용됩니다."));

        // 바다 입체 효과 — 지도 셰이더가 바다 칸에 물결 굴곡·햇빛·깊이·물보라를 얹는다.
        // 배 중심 — 가장자리에서 화면을 넘기지 않고 배를 늘 한가운데에 둔다. 아직 다듬는 중이라 실험에 둔다.
        // 뭍 자동이동 — 발견물 지도에서 발견물 점을 오른쪽 단추로 누르면 그 자리까지 걸어간다.
        lab.Children.Add(Toggle("뭍 자동이동", GameSettings.LandAutoWalk, on => GameSettings.LandAutoWalk = on,
            "원본에 없는 것입니다 — 뭍에 올라 있을 때 발견물 지도를 열고 발견물 점에 마우스를 올리면 점에 흰 테두리가 생깁니다."
            + " 그 점을 오른쪽 단추로 누르면 지도가 닫히고 그 자리까지 뭍길을 찾아 저절로 걸어갑니다(바다 자동항해와 같은 마디 따라가기)."
            + " 세계지도 창에서도 빈 곳을 오른쪽 단추로 눌러 「여기로 자동이동」을 고르면 그 자리까지 걸어갑니다."
            + " 길을 못 찾거나 바다에 있으면 아래 줄에 알립니다. 사건이 나면 멈춥니다."));

        lab.Children.Add(Toggle("녹화용 창 합치기", GameSettings.CaptureMirror, on => GameSettings.CaptureMirror = on,
            "녹화 앱에서 「창 지정」으로 찍을 때 도시 화면이 빠지는 것을 막습니다 — 도시 화면을 게임 창 안에 그대로 비춰 그립니다."
            + " 눈에 보이는 것은 그대로입니다. 메뉴와 대화 상자는 아직 안 비춥니다."));

        lab.Children.Add(Toggle("배 중심", GameSettings.ShipCentered, on => GameSettings.ShipCentered = on,
            "원본에 없는 것입니다 — 원본은 배가 화면 가장자리에 닿으면 화면을 한 번에 넘깁니다."
            + " 켜면 배를 늘 화면 한가운데에 두고 지도가 배를 따라 실시간으로 흐릅니다. 뭍에서 말로 다닐 때도 같습니다."));
        hires.Children.Add(SeaControls(options));
        hires.Children.Add(HiResSeaControls(options));
        // 대항해시대4 지도 그림 — 두 게임 지도가 같은 2500x1250 격자라 그림만 갈아 끼운다.
        hires.Children.Add(Toggle("대항해시대4 지도 그림", options.Dk4MapArtOn(), options.SetDk4MapArt,
            "세계지도를 대항해시대4 지도 그림으로 그립니다. 처음 켤 때 지도 파일을 내려받습니다. 지나갈 수 있는 곳은 그대로입니다"));
        hires.Children.Add(Toggle("뭍 세부 질감", options.LandDetailOn(), options.SetLandDetail,
            "지도를 키웠을 때 원본 도트는 그대로 두고, 지형마다 화면 해상도의 잔무늬를 얇게 얹습니다 —"
            + " 사막은 모래 결, 산은 바위 결, 숲은 잎 덩이, 평지는 풀 결. 도시·발견물 그림과 물은 건드리지 않습니다."
            + " 키울수록 짙어집니다."));
        hires.Children.Add(Toggle("도트 확대 필터", options.PixelFilterOn(), options.SetPixelFilter,
            "지도를 키웠을 때(칸이 화면 네 점보다 클 때) 원본 도트의 대각선 계단을 사선으로 깎아 매끈하게 그립니다."
            + " 바다·뭍·해안·도시 그림과 내 배 그림 모두에 듭니다. 바둑판 잔무늬는 그대로 둡니다."));
        hires.Children.Add(Toggle("배 항적", options.ShipWakeOn(), options.SetShipWake,
            "원본에 없는 덧그림입니다 — 바다에 뜬 내 배 뒤로 지나온 길을 따라 물거품 항적이 벌어지며 스러지고,"
            + " 배 밑에 옅은 그림자가 깔리고 배가 살짝 출렁입니다. 빠를수록 항적이 길고, 서면 사라집니다."
            + " 켜 둔 동안은 화면을 계속 다시 그립니다. 남의 배와 뭍의 말에는 안 듭니다."));
        hires.Children.Add(Toggle("도시 그림 크게", GameSettings.CityPicLarge, on => GameSettings.CityPicLarge = on,
            "원본에 없는 것입니다 — 입항했을 때 도시 그림만 아래 배율만큼 키워 띄웁니다(기본 1.5배). 함대 · 발견물 쪽지와"
            + " 시설 명령 창, 도시 안에서 뜨는 창은 원래 크기 그대로입니다. 화면을 넘으면 들어가는 데까지만 키웁니다."
            + " 「도시 그림 업스케일링」을 함께 켜면 키운 그림이 매끈합니다. 다음에 입항할 때부터 듭니다."));
        hires.Children.Add(Select("도시 그림 배율",
            [.. GameSettings.CityPicZoomChoices.Select(z => $"{z:0.##}배")],
            Math.Max(0, Array.IndexOf(GameSettings.CityPicZoomChoices, GameSettings.CityPicZoom)),
            i => GameSettings.CityPicZoom = GameSettings.CityPicZoomChoices[i],
            "모드 「도시 그림 크게」에서 도시 그림을 보통 크기의 몇 배로 띄울지 고릅니다."));
        hires.Children.Add(CityUpscaleControls());
        hires.Children.Add(PortraitUpscaleControls());
        hires.Children.Add(Toggle("선박 업스케일링", GameSettings.ShipUpscale,
            on =>
            {
                GameSettings.ShipUpscale = on;
                Local.Helpers.ShipSprites.Invalidate();
            },
            "원본에 없는 덧그림입니다 — 바다에 뜬 내 배를 원본 48x48 도트 대신, 그것을 업스케일 모델(Rebout Blend 4x)로"
            + " 네 배 키운 192x192 그림으로 그립니다. 지도를 키워도 배의 윤곽이 계단지지 않습니다."
            + " 끄면(기본) 원본 도트 그대로입니다. 남의 배와 뭍의 말에는 안 듭니다."));
        hires.Children.Add(Toggle("부드러운 구름", options.SmoothCloudsOn(), options.SetSmoothClouds,
            "원본 구름은 한 점 걸러 찍은 바둑판 무늬로 반투명을 흉내 내서, 지도를 키우면 격자가 그대로 커집니다."
            + " 켜면 그 무늬를 참 반투명으로 풀어 매끈하게 늘려 그립니다. 비치는 정도는 원본과 같습니다."));

        // 작위 — 공적 · 작위 · 혜택.
        lab.Children.Add(Toggle("작위", GameSettings.Nobility, on => GameSettings.Nobility = on,
            "원본에 없는 것입니다 — 발견물을 보고할 때마다 공적(힌트 등급 x 10)이 쌓이고, 교역소 「투자」로도 1000닢마다 공적 1 이 쌓입니다. 공적이 차면 술집에서"
            + " 「본국 왕궁에서 찾는다」는 말을 듣습니다. 본국 수도 왕궁에 들면 국왕이 작위를 내립니다(향사 · 훈작사 · 기사 · 남작 · 자작 · 백작 · 후작 · 공작 · 대공)."
            + " 작위마다 패시브 혜택이 붙고 쌓입니다 — "
            + string.Join(", ", Engine.Town.Passives.All.Where(p => p.Rank > 0).Select(p => $"{Engine.Town.Nobility.Names[p.Rank]}: {p.Name}"))
            + $", {Engine.Town.Nobility.Names[Engine.Town.Nobility.MaxRank]}: {Engine.Town.Nobility.GrandPerk}. 언어가 1 오르는 것이 아닙니다."
            + " 패시브는 도구 앱 「요소 → 패시브」에서 만들고 고칩니다."
            + " 자택 「보관」 창의 「넓히기」로 향사 · 기사부터 공작까지 작위 하나마다 한 번, 보관함을 20칸 넓힙니다(k 번째 넓히기는 금화 k x 10만닢 — 공작이면 239칸, 훈작사는 넓히기가 없습니다)."
            + " 넓히기마다 먼저 조합 「의뢰」로 목재 100통을 실어 와야 합니다(작위를 받으면 조합에 의뢰가 나옵니다)."
            + " 인물정보에 작위와 공적, 「작위」 단추가 나옵니다."));

        // 하드코어 모드 — 여기서 켜야 NEW GAME 에서 하드코어로 할지 묻는다. 하드코어 판은 게임 오버가 되면 세이브가 모두 지워진다.
        lab.Children.Add(Toggle("하드코어 모드", GameSettings.HardcoreMode,
            on => GameSettings.HardcoreMode = on,
            "원본에 없는 것입니다 — 여기서 켜야 NEW GAME 에서 하드코어 캐릭터로 만들 수 있습니다."
            + " 켜 두면 NEW GAME 에 「하드코어로 시작한다(HARD)」가 붙습니다."
            + " 하드코어로 시작한 주인공은 한 번 게임 오버가 되면 그 주인공의 세이브와 자동저장이 모두 지워져 다시 할 수 없습니다."
            + " 하드코어로 하는 동안 제목 줄이 붉어지고 가운데에 「Hard」가 보입니다."));

        // 시나리오 모드 — 손으로 지은 주인공과 이야기로 시작한다.
        lab.Children.Add(Toggle("시나리오 모드(베타)", GameSettings.ScenarioMode, on =>
            {
                // 아직 다듬는 중이라 켤 때 한 번 알린다.
                if (on) NoticeDialog.Show(this, "개발중인 기능이라서 플레이가 원활하지 않을 수 있습니다.", "시나리오 모드(베타)");
                GameSettings.ScenarioMode = on;
            },
            "원본에 없는 것입니다 — 아직 개발 중인 기능이라 플레이가 원활하지 않을 수 있습니다. 켜면 NEW GAME 에 「시나리오로 시작한다」가 붙어, 라몬 · 에밀리오처럼 미리 만든 주인공과 그 사람의 이야기로 시작합니다."
            + " 지어 둔 시나리오가 하나도 없으면 줄이 안 나옵니다."
            + " 시나리오는 개발 창의 「시나리오…」에서 짓고, 장면은 대본 편집기로 적습니다."
            + " 시나리오의 주인공은 초심자용 주인공처럼 누적 캐릭터로 등록할 수 없습니다."));

        // 제노바 · 잉글랜드 국적 — 새 주인공 국적에 둘을 더한다. 파워업키트가 켠다.
        character.Children.Add(Toggle("제노바 · 잉글랜드 국적", GameSettings.MoreNations, on => GameSettings.MoreNations = on,
            "원본에 없는 것입니다 — 새 주인공을 만들 때 국적으로 포르투갈 · 에스파니아 말고 제노바 공화국 · 잉글랜드 왕국도 고를 수 있습니다."
            + " 제노바는 제노바, 잉글랜드는 런던의 자택에서 시작하고, 처음 언어는 모국어(로망스어 · 게르만어) 3에 포르투갈어 · 에스파냐어 2입니다."
            + " 토르데시야스 조약에는 걸리지 않습니다. 직업별 개인 이야기는 없습니다."));

        // 망명 — 리스본 · 세비야 · 런던 왕궁에서 그 나라로 국적과 자택을 옮긴다. 파워업키트가 켠다.
        character.Children.Add(Toggle("망명", GameSettings.Exile, on => GameSettings.Exile = on,
            "원본에 없는 것입니다 — 리스본 · 세비야 · 런던 왕궁과 제노바 총독부에 「망명」 줄이 생겨, 그 나라(포르투갈 · 에스파니아 · 잉글랜드 · 제노바)로 국적을 옮기고 자택도 그 도시로 옮깁니다."
            + " 명성 60000 이상과 그 왕궁 국왕과의 친밀도 75 이상이 필요하고, 망명하면 금화 1000000닢과 명성 50000이 깎입니다."
            + " 후원자와 계약 중이거나 의뢰를 수행하는 중에는 망명할 수 없습니다."));

        // 누적 캐릭터 — 올라 있는 은퇴 제독을 한 사람씩 지우거나 「등장 안 함」을 켠다. 원본은 한 사람씩 지울 길이 없다.
        character.Children.Add(CumulativeButton(options));

        // 대화만 되던 인물 고용 — 고용 상태 1(대화만) 인물도 술집에서 고용한다.
        character.Children.Add(Toggle("대화만 되던 인물 고용", GameSettings.HireTalkOnly, on => GameSettings.HireTalkOnly = on,
            "원본에 없는 것입니다 — 원본에서는 술집에서 말만 걸 수 있고 고용할 수 없던 인물 57명을 고용할 수 있게 합니다."
            + " 알 베자스 · 옷토 스피놀라 · 조안 · 카타리나 · 하이레딘 형제 등입니다. 고용에 드는 명성은 다른 인물과 같습니다."));

        // 특별주문 — 조선소에서 가진 배와 옵션까지 똑같은 배를 산다.
        // 부하 해고 — 부하편성 오른쪽 단추에 「해고한다」.
        var dismiss = Toggle("부하 해고", GameSettings.MateDismiss, on => GameSettings.MateDismiss = on,
            "원본에 없는 것입니다 — 여관 · 술집 「부하편성」의 결정 오른쪽에 「해고」 단추가 생깁니다. 부하 줄을 눌러 잡고 「해고」를 누릅니다."
            + " 해고하면 계약이 끝나 재계약을 안 맺었을 때처럼 「또 일이 있으면 불러 주십시오!」 하고 떠나고,"
            + " 그 뒤로는 여느 인물처럼 제 갈 길을 갑니다(다시 술집에서 고용할 수 있습니다).");
        character.Children.Add(dismiss);
        // 그 밑 — 보고 시 재계약 끄기. 부하 해고를 켰을 때만 살아 있다.
        var skip = Toggle("보고 시 재계약 끄기", GameSettings.SkipRecontract, on => GameSettings.SkipRecontract = on,
            "부하 해고를 켰을 때만 듭니다(기본 켬) — 후원자에게 보고해 계약이 끝나도 부하마다 「한번 더 제독의 배를 탈 수 있습니다」를"
            + " 묻지 않습니다. 부하는 선금 없이 그대로 남고, 내보내고 싶으면 부하편성에서 해고합니다. 끄면 원본처럼 물어봅니다.");
        skip.Margin = new Thickness(18, skip.Margin.Top, skip.Margin.Right, skip.Margin.Bottom);
        skip.IsEnabled = dismiss.IsChecked == true;
        dismiss.Checked += (_, _) => skip.IsEnabled = true;
        dismiss.Unchecked += (_, _) => skip.IsEnabled = false;
        character.Children.Add(skip);

        // 후원자에게 무기 · 방어구 받기 — 보고 때 증거품이 무기 · 방어구면 가지겠냐고 묻는다.
        general.Children.Add(Toggle("후원자에게 무기·방어구 받기", GameSettings.PatronGivesArms, on => GameSettings.PatronGivesArms = on,
            "원본에 없는 것입니다 — 원본은 후원자에게 보고하면 서적만 돌려주고 나머지 증거품은 후원자가 가져가, 엑스칼리버 같은 무기 · 방어구를"
            + " 가지려면 계약 없이 찾아 항구에서 발표해야 했습니다. 켜면 보고할 때 증거품이 무기 · 방어구면 후원자가 가지겠냐고 묻습니다."
            + " 가지면 남은 사례(계약금은 이미 받았습니다)를 그 후원자와의 친밀도만큼 깎습니다 — 친밀도 0 이면 사례가 없고,"
            + " 20 마다 20% 씩 덜 깎아 81 이 넘으면 다 받습니다. 여럿을 가져도 한 번만 깎습니다."));

        // 여급 보고 대행 — 친해진 여급이 후원자 도시로 가는 항해사 편에 보고를 보내 준다(요청).
        general.Children.Add(Toggle("여급 보고 대행", GameSettings.BarmaidProxyReport, on => GameSettings.BarmaidProxyReport = on,
            "원본에 없는 것입니다 — 켜면 여급과 이야기할 때 「보고를 부탁한다」 줄이 서고, 친밀도가 80 이상이고 보고할 발견물이 있으면 고를 수 있습니다(아니면 흐리게 보입니다)."
            + " 계약한 후원자의 도시로 가는 항해사에게 부탁해, 그 자리에서 직접 보고한 것과 같은 사례 · 명성 · 친밀도를 받습니다."
            + " 증거품은 함께 보내므로 돌려받을 수 없습니다(「후원자에게 무기·방어구 받기」도 묻지 않습니다)."
            + " 후원자에게 빌린 배는 직접 보고할 때처럼 함께 돌려보냅니다. 서적이 증거품인 발견물, 후원자가 있는 도시에서는 부탁할 수 없습니다."));

        // 여급 통역 — 말이 안 통하는 여급과도 부관 · 통역이 옮겨 주어 친해질 수 있다(요청).
        general.Children.Add(Toggle("여급 통역", GameSettings.BarmaidInterpreter, on => GameSettings.BarmaidInterpreter = on,
            "원본에 없는 것입니다 — 원본은 여급 말을 제독이 직접 해야 설득 · 선물 · 프로포즈를 할 수 있어, 부관이나 통역이 말을 해도 친밀도를 올릴 길이 막혔습니다."
            + " 켜면 부관 · 통역이 그 여급 말을 할 때 옮겨 주어 여급 말이 또렷이 들리고, 설득 · 선물 · 프로포즈 줄이 섭니다."));

        // 수에즈 운하 — 지중해와 수에즈만 사이에 바닷길.
        general.Children.Add(Toggle("수에즈 운하", GameSettings.SuezCanal,
            on => { GameSettings.SuezCanal = on; WorldMapWindow.Current?.RefreshCanals(); },
            "원본에 없는 것입니다(운하는 1869년) — 포트사이드와 수에즈 사이 지협에 두 칸 폭의 바닷길을 뚫어, 지중해에서 홍해로"
            + " 배로 곧장 지나갈 수 있게 합니다.",
            images: ["suez-canal.png"]));

        // 파나마 운하 — 카리브해와 파나마만 사이에 바닷길(요청).
        general.Children.Add(Toggle("파나마 운하", GameSettings.PanamaCanal,
            on => { GameSettings.PanamaCanal = on; WorldMapWindow.Current?.RefreshCanals(); },
            "원본에 없는 것입니다(운하는 1914년) — 파나마 바로 옆 지협에 두 칸 폭의 바닷길을 뚫어, 카리브해에서 태평양으로"
            + " 배로 곧장 지나갈 수 있게 합니다. 남아메리카 끝을 돌아가지 않아도 됩니다."));

        // 해적 국가 나소 — 바하마에 해적 공화국의 나소를 세운다(요청).
        general.Children.Add(Toggle("해적 국가 나소", GameSettings.PirateHaven,
            on => { GameSettings.PirateHaven = on; WorldMapWindow.Current?.RefreshFoundedCities(); },
            "원본에 없는 것입니다 — 바하마 뉴프로비던스 섬(플로리다 남동쪽, 쿠바 북쪽)에 해적 공화국의 근거지 나소가 지도에 나타납니다."
            + " 누구나 드나들 수 있고, 총독부의 에드워드 티치(검은수염)에게 「해적 가담」을 하면 국적이 해적 공화국이 되고 자택이 나소로 옮겨집니다."
            + " 그 대신 항구를 가진 모든 나라와 적대가 되고, 모든 나라의 모든 후원자가 수배를 내려 추격대와 현상금 사냥꾼이 쫓아옵니다."
            + " 원래 나라로 돌아가려면 그 나라 왕궁에서 망명해야 합니다 — 수배가 풀리고 적대도 처음으로 돌아갑니다.",
            images: ["pirate-haven.png"]));

        // 모든 도시 등장 — 신대륙 식민 도시를 등장 연도와 상관없이 다 세운다(건의).
        general.Children.Add(Toggle("모든 도시 등장", GameSettings.AllCities,
            on => { GameSettings.AllCities = on; WorldMapWindow.Current?.RefreshFoundedCities(); },
            "원본에 없는 것입니다 — 아메리카 등 나중에 생기는 신도시를 등장 연도와 상관없이 모두 지도에 나타나게 합니다."
            + " 끄면 원래 등장 연도대로 돌아가는데, 켜 둔 동안 등장 연도가 된 도시는 그대로 남습니다."
            + " 멕시코는 아스텍 이벤트로만 나타납니다."));

        // 교역품별 시세 — 도시마다 물건마다 시세를 따로 둔다. 시세 꼼수를 막으려고 켠 채로 시작한다.
        general.Children.Add(Toggle("교역품별 시세", GameSettings.GoodsMarkets, on => GameSettings.GoodsMarkets = on,
            "원본과 다릅니다 — 도시마다 교역품마다 시세를 따로 둡니다. 팔면 그 물건 시세만 내려가고 사면 오르며,"
            + " 매달 100% 쪽으로 남은 차이의 1/5 씩 돌아옵니다(10%~250%). 금 · 은도 그 물건 시세를 탑니다."
            + " 도시마다 판 개수도 셉니다 — 많이 풀릴수록 그 물건 값이 내려가(규모 2 도시는 500개, 규모 4 도시는 1750개에 절반)"
            + " 매달 1/6 씩 팔려 나가 돌아옵니다."
            + " 아이템 · 조선소 · 술집이 따르는 도시 물가는 거래로 움직이지 않습니다."
            + " 원본은 거래가 도시 시세 하나를 밀어, 값이 고정인 금 · 은을 팔아 시세를 1 까지 떨어뜨리면 아이템 · 개조가 거의 공짜였습니다. 기본은 켜져 있습니다."));
        general.Children.Add(Select("교역품 값 배율",
            [.. GameSettings.GoodsPriceScales.Select(n => n == 1 ? "1배 (원본)" : $"{n}배")],
            Math.Max(0, Array.IndexOf(GameSettings.GoodsPriceScales, GameSettings.GoodsPriceScale)),
            i => GameSettings.GoodsPriceScale = GameSettings.GoodsPriceScales[i],
            "교역소의 사는 값 · 파는 값을 다 이만큼 곱합니다 — 같은 장사로 남는 돈이 그만큼 커집니다."
            + " 시세가 움직이는 폭은 배율로 나눠 원본과 같습니다. 기본은 3배입니다."));

        // 도시 투자 성장 — 교역소에 투자한 돈이 쌓이면 그 도시 규모가 오른다. 원본에 없다.
        general.Children.Add(Toggle("도시 투자 성장", GameSettings.InvestGrowth, on => GameSettings.InvestGrowth = on,
            "원본에 없는 것입니다 — 교역소에 「투자」 줄이 생기고, 투자한 돈이 쌓이면 그 도시의 규모가 오릅니다(최대 7)."
            + " 다음 규모로 오르는 데 「10만 닢 x 올라갈 규모」가 듭니다(0→1 은 10만, 6→7 은 70만)."
            + " 규모가 오르면 교역소 물건이 늘고 시세가 덜 흔들리며, 조선소 · 후원자 함대 · 그 도시 수비 병력도 그 규모를 따릅니다."
            + " 항구가 자라면 딸린 내륙 도시(세비야 → 톨레도 따위)의 특산품도 그만큼 늘어납니다."
            + " 규모가 5 이상이 되면 지도의 도시 그림이 같은 문화권의 큰 도시 그림으로 바뀝니다(둘레가 육지일 때)."));
        general.Children.Add(Toggle("조선소 특별주문", GameSettings.SpecialOrder, on => GameSettings.SpecialOrder = on,
            "원본에 없는 것입니다 — 조선소 「구입」 아래에 「특별주문」 줄이 생깁니다. 가진 배 가운데 그 조선소가 파는 선체를 고르면"
            + " 포탑 · 대포 · 돛 · 개조까지 똑같은 새 배를 짓습니다. 값은 새 배값에 개조비 장부 · 포탑 · 대포 · 선수상 값을 더한 것입니다."
            + " 그 마을에서 안 파는 선수상은 빼고, 안 파는 대포는 바꿔 달지 묻습니다."));

        // 추가 선박 — 앱에 실은 배(asset/ship-added)를 조선소에 낼지. 파워업키트가 켠다. 이미 산 배는 끄더라도 그대로 쓴다.
        general.Children.Add(Toggle("추가 선박", GameSettings.ExtraShips, on => GameSettings.ExtraShips = on,
            "원본에 없는 것입니다 — 원본 선체에 더해 넣은 배(바사 · 케치 등)를 조선소에서 팝니다."
            + " 바사는 제노바, 케치는 암스테르담 조선소에 나옵니다."
            + " 끄면 더해 넣은 배가 조선소에 나오지 않습니다. 이미 산 배는 그대로 쓸 수 있습니다."));

        // 오프닝 동영상 — 원본은 켤 때마다 로고와 오프닝을 튼다(0x00410AE3 · 0x00410B22).
        // 줄은 「끄기」로 낸다 — 체크하면 건너뛴다는 쪽이 알아보기 쉽다. 적는 값(PlayOpeningMovie)은 그대로라 거꾸로 잇는다.
        general.Children.Add(Toggle("오프닝 동영상 끄기", !GameSettings.PlayOpeningMovie,
            on => GameSettings.PlayOpeningMovie = !on,
            "체크하면 켤 때 로고(LOGO.AVI)와 오프닝(OPEN.AVI) 동영상을 건너뛰고 곧장 메인메뉴로 갑니다."
            + " 체크를 풀면 원본처럼 켤 때마다 둘 다 틉니다."));

        // 새 발견물 동영상 — 원본 자리를 갈아 끼운 동영상(asset/movie)을 틀지. 끄면 원본 동영상이 나온다.
        general.Children.Add(Toggle("새 발견물 동영상", GameSettings.NewDiscoveryMovies,
            on => GameSettings.NewDiscoveryMovies = on,
            "체크하면 발견할 때 새로 만든 동영상을 틉니다. 체크를 풀면 원본의 발견물 동영상이 나옵니다."
            + " 원본에 없는 발견물의 동영상은 그대로 나옵니다."));

        // 괴물 다시 만나기 — 원본은 바다 괴물을 한 번 놓치면 그 발견물 사건이 다시 안 뜬다.
        general.Children.Add(Toggle("괴물 다시 만나기", GameSettings.MonsterRetry,
            on => GameSettings.MonsterRetry = on,
            "원본에 없는 것입니다 — 바다에서 만난 괴물(크라켄 · 시서펜트 · 식인상어 · 맨터)을 놓쳐도 그 자리를 벗어났다가"
            + " 다시 가면 또 만납니다. 원본은 한 번 놓치면 다시 나오지 않습니다."));

        // 성문으로 나서도 배 보이기 — 원본은 입항한 도시의 성문으로 나서면 바다에 배가 없고 물가 승선도 안 된다.
        general.Children.Add(Toggle("성문으로 나서도 배 보이기", GameSettings.PortShipAshore,
            on => GameSettings.PortShipAshore = on,
            "원본에 없는 것입니다 — 입항한 도시의 성문으로 나서도 도시 앞바다에 배가 보이고, 그 배 곁 물가에서 승선할 수 있습니다."
            + " 원본은 성문으로 나서면 배가 안 보이고, 그 도시로 돌아가야 배에 오릅니다."));


        // 직업 누르면 다시 굴림 — 원본은 직업을 바꿔도 안 굴린다(0x0045D8DA).
        character.Children.Add(Toggle("직업 누르면 다시 굴림", GameSettings.RerollOnJob,
            on => GameSettings.RerollOnJob = on,
            "원본에 없는 것입니다 — 새 주인공(NORMAL) 능력치 창에서 직업 단추를 누를 때마다 능력치와 보너스를 새로 굴립니다."
            + " 넣어 둔 보너스는 도로 걷힙니다. 끄면 원본처럼 직업은 기본 기술만 정합니다."));

        // 해적 조우 확률 — 바다 주사위 폭(유럽 700 · 동쪽 400)을 배수로 나눈다(0x0048CABA).
        general.Children.Add(Select("해적 조우 확률",
            [.. GameSettings.SeaRaidScales.Select((s, i) =>
                s == 0 ? "안 만남" : i == GameSettings.DefaultSeaRaidScale ? $"x{s} (원본)" : $"x{s}")],
            GameSettings.SeaRaidScale,
            i => GameSettings.SeaRaidScale = i,
            "바다에서 해적(유럽 바다)·이슬람 함대(동지중해~아라비아해)가 붙는 확률의 배수입니다."
            + " 원본은 걸음마다 유럽 700분의 1, 동쪽 400분의 1입니다. 「안 만남」이면 아예 붙지 않습니다."
            + " 지도에 보이는 적 함대와 마주치는 것은 따로라 바뀌지 않습니다."));

        // 마을·항구에 들고 날 때 보내는 날수. 원본은 열흘씩이라 오가는 시험이 더디다. 「편의성」 탭에 둔다.
        rows.Children.Add(Select("출입 일수",
            [.. Enumerable.Range(GameSettings.MinPortDays,
                                 GameSettings.MaxPortDays - GameSettings.MinPortDays + 1)
                          .Select(n => n == GameSettings.DefaultPortDays ? $"{n}일 (원본)" : $"{n}일")],
            GameSettings.PortDays - GameSettings.MinPortDays,
            i => GameSettings.PortDays = i + GameSettings.MinPortDays,
            $"항구·마을에 들어가고 나올 때 각각 지나는 날수. 원본 기본값 {GameSettings.DefaultPortDays}일입니다."
            + " 바꾼 값은 다음 출입부터 곧바로 듭니다."));

        // 해상전 배속 — 포격 · 이동 · 백병전 몸짓을 빨리 돌린다(요청).
        rows.Children.Add(Select("해상전 배속",
            [.. GameSettings.SeaBattleSpeeds.Select((s, i) => i == 0 ? $"x{s} (원본)" : $"x{s}")],
            GameSettings.SeaBattleSpeed,
            i => GameSettings.SeaBattleSpeed = i,
            "원본에 없는 것입니다 — 해상전에서 배가 움직이고 포를 쏘고 백병전을 벌이는 몸짓을 이 배수만큼 빨리 돌립니다."
            + " 셈과 결과는 그대로이고, 바꾼 값은 해상전 중에도 곧바로 듭니다."));

        // 인물 이동 — 떠날지 굴리는 때와 확률. 원본은 매월 1일 5분의 1이다.
        // 첫 줄(0)이 원본 「매월 1일」이고, 그 뒤 줄 번호가 곧 날수다.
        character.Children.Add(Select("이동 주기",
            ["매월 1일 (원본)", .. Enumerable.Range(1, GameSettings.MaxPersonRollDays).Select(n => $"{n}일마다")],
            GameSettings.PersonRollDays,
            i => GameSettings.PersonRollDays = i,
            "인물(14~200번)이 떠날지 굴리는 때. 원본은 매월 1일입니다. N일마다는 1480년 1월 1일부터 셉니다."
            + " 역사 항해자 대본은 늘 매월 1일입니다."));
        character.Children.Add(Select("떠날 확률",
            [.. Enumerable.Range(GameSettings.MinPersonMoveOdds,
                                 GameSettings.MaxPersonMoveOdds - GameSettings.MinPersonMoveOdds + 1)
                          .Select(n => n == 1 ? "1분의 1 (반드시)" : $"{n}분의 1")],
            GameSettings.PersonMoveOdds - GameSettings.MinPersonMoveOdds,
            i => GameSettings.PersonMoveOdds = i + GameSettings.MinPersonMoveOdds,
            $"굴릴 때마다 떠날 확률. 원본은 {GameSettings.DefaultPersonMoveOdds}분의 1입니다."));
        // NPC 대기 일수 — 닿고 나서 이만큼은 떠날지 굴리지 않는다. 원본은 예순 날(0x00432617).
        character.Children.Add(Select("NPC 대기 일수",
            [.. GameSettings.PersonRestChoices.Select(n => n == GameSettings.DefaultPersonRestDays ? $"{n}일 (원본)" : $"{n}일")],
            Math.Max(0, Array.FindLastIndex(GameSettings.PersonRestChoices, n => n <= GameSettings.PersonRestDays)),
            i => GameSettings.PersonRestDays = GameSettings.PersonRestChoices[i],
            $"인물이 도시에 닿고 나서 쉬는 날수. 그동안은 떠나지 않습니다. 원본은 {GameSettings.DefaultPersonRestDays}일입니다."
            + " 「이동 주기」 · 「떠날 확률」을 올려도 바다에서 인물이 잘 안 보이면 이 값을 줄이십시오 — 길 위에 있는 사람이 늘어납니다."));
        // 향상된 NPC 이동 — 원본은 두 도시를 곧게 이어 육지 위로도 지나간다. 켠 채로 시작한다.
        character.Children.Add(Toggle("향상된 NPC 이동", GameSettings.NpcSeaRoute,
            on => GameSettings.NpcSeaRoute = on,
            "원본에 없는 것입니다 — 바다의 인물 함대가 육지를 가로지르지 않고 자동항해처럼 바닷길을 따라 다닙니다."
            + " 갈 도시도 가까운 곳(지도 400칸 안)에서 먼저 고릅니다. 도착하는 날은 원본과 같습니다."
            + " 원본은 두 도시를 곧게 이어 육지 위로도 지나갑니다. 기본은 켜져 있습니다."));

        // 해적 추격 — 원본에 없다. 대항해시대2 의 하이레딘처럼 명성이 높으면 해적이 쫓아온다.
        character.Children.Add(Toggle("해적 추격", GameSettings.PirateHunt,
            on => GameSettings.PirateHunt = on,
            "원본에 없는 것입니다 — 명성이 아래 값을 넘으면, 바다에서 가까이(지도 250칸 안) 있는 해적 함대가 목적지 대신"
            + " 주인공 함대를 쫓아옵니다. 두 칸 안으로 붙으면 묻지 않고 덮쳐 해전이 됩니다. 한 번에 둘까지 쫓고,"
            + " 따돌리거나 싸우고 나면 그 해적은 30일 동안 쫓지 않습니다. 육지에 있거나 도시에 들어가면 쫓기를 그만둡니다."));
        character.Children.Add(Select("추격 명성",
            [.. GameSettings.PirateHuntFameChoices.Select(n => $"명성 {n:N0}")],
            Math.Max(0, Array.IndexOf(GameSettings.PirateHuntFameChoices, GameSettings.PirateHuntFame)),
            i => GameSettings.PirateHuntFame = GameSettings.PirateHuntFameChoices[i],
            "모드 「해적 추격」에서 해적이 쫓기 시작하는 명성입니다."));

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 12),
        };
        // 닫기는 게임 띠 단추다 — 설정·단축키 창과 같이 원본 단추 결로 맞춘다.
        buttons.Children.Add(new GameButton("닫기", Close, width: 110));

        // 설명 칸 · 찾기 판의 스크롤바도 창 색에 맞춘다(요청).
        this.DarkScrollBars();
        var title = GameUi.TitleBar("모드", Close);
        GameUi.EnableDrag(this, title);

        // 오른쪽 설명 칸 — 줄 이름과 설명을 한 판에 담는다.
        var tip = new StackPanel();
        tip.Children.Add(_tipName);
        tip.Children.Add(_tipText);
        tip.Children.Add(_tipImages);

        var side = new Border
        {
            Width = TipWidth,
            Margin = new Thickness(0, 10, 12, 4),
            Padding = new Thickness(10, 8, 10, 8),
            Background = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)),
            BorderBrush = GameUi.Edge,
            BorderThickness = new Thickness(1),
            // 긴 설명 · 그림이 창을 키우지 않게 칸 안에서 굴린다 — 칸 높이는 왼쪽 목록에 맞춘다(아래 SizeChanged).
            Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = tip },
        };

        // 두 판을 한 칸에 겹쳐 두고 안 보이는 쪽은 Hidden 으로 — 자리를 지켜 탭을 넘겨도 창 크기가 안 바뀐다.
        // 권장 판은 다른 줄들이 다 선 뒤에 짓는다 — 묶음이 그 줄들의 체크 칸을 찾아 켜고 끈다.
        PresetControls(preset);
        // 파워업키트를 골라 둔 채 열었으면 그 묶음을 켜 두고 잠근다.
        LockPowerUp(GameSettings.ModPreset == PowerUpPreset);
        var pages = new Grid();
        pages.Children.Add(preset);
        pages.Children.Add(rows);
        rows.Visibility = Visibility.Hidden;
        pages.Children.Add(info);
        pages.Children.Add(overlay);
        pages.Children.Add(mini);
        pages.Children.Add(hires);
        pages.Children.Add(ui);
        pages.Children.Add(extra);
        pages.Children.Add(character);
        pages.Children.Add(discovery);
        pages.Children.Add(general);
        pages.Children.Add(lab);
        info.Visibility = Visibility.Hidden;
        overlay.Visibility = Visibility.Hidden;
        mini.Visibility = Visibility.Hidden;
        hires.Visibility = Visibility.Hidden;
        ui.Visibility = Visibility.Hidden;
        extra.Visibility = Visibility.Hidden;
        character.Visibility = Visibility.Hidden;
        discovery.Visibility = Visibility.Hidden;
        lab.Visibility = Visibility.Hidden;
        general.Visibility = Visibility.Hidden;

        // 판들은 굴림 칸에 담는다 — 평소에는 굴리지 않고(판 높이 그대로), 찾는 동안만 그 높이에 묶어 두고 굴린다.
        _list = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = pages,
        };
        _pages = pages;
        _list.SizeChanged += (_, e) => side.Height = Math.Max(0, e.NewSize.Height - 14);
        var body = new StackPanel { Orientation = Orientation.Horizontal };
        body.Children.Add(_list);
        body.Children.Add(side);

        var tabs = Tabs(
        [
            ("권장", preset), ("편의성", rows), ("정보", info), ("오버레이", overlay), ("지도", mini), ("고해상도", hires), ("UI", ui),
            ("추가 기능", extra),
            ("캐릭터", character), ("발견물", discovery), ("일반", general), ("실험", lab),
        ]);
        BuildSearchIndex();

        var stack = new StackPanel();
        stack.Children.Add(title);
        stack.Children.Add(SearchBar());
        stack.Children.Add(tabs);
        stack.Children.Add(body);
        stack.Children.Add(buttons);

        Content = new Border
        {
            Background = GameUi.Back,
            BorderBrush = GameUi.Edge,
            BorderThickness = new Thickness(2),
            Margin = new Thickness(4),
            Child = stack,
        };

        // Esc — 찾는 말이 있으면 먼저 지우고, 없으면 창을 닫는다. Ctrl+F — 찾기 칸으로.
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
            {
                _search.Focus();
                _search.SelectAll();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && _search.Text.Length > 0)
            {
                _search.Text = "";
                e.Handled = true;
            }
        };
        KeyDown += (_, e) => { if (e.Key is Key.Escape) Close(); };
        // 열자마자 글쇠를 치면 곧바로 찾도록 찾기 칸에 커서를 둔다.
        Loaded += (_, _) =>
        {
            _search.Focus();
            if (!string.IsNullOrEmpty(options.StartQuery)) _search.Text = options.StartQuery;
        };
    }

    /// <summary>탭 하나 — 머리 이름 · 머리 · 판.</summary>
    private readonly List<(string Name, Border Head, StackPanel Page)> _tabs = [];

    /// <summary>마지막으로 고른 탭의 판 — 찾기를 끝내면 이 판으로 돌아간다.</summary>
    private StackPanel? _current;

    /// <summary>탭 머리 — 「편의성」·「일반」. 누른 쪽 판만 보이고 머리는 밝게 선다.</summary>
    private FrameworkElement Tabs(IReadOnlyList<(string Name, StackPanel Page)> pages)
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 8, 12, 0) };
        foreach (var (text, page) in pages)
        {
            var head = new Border
            {
                BorderBrush = GameUi.Edge,
                BorderThickness = new Thickness(1, 1, 1, 0),
                Padding = new Thickness(12, 4, 12, 4),
                Margin = new Thickness(0, 0, 4, 0),
                Cursor = Cursors.Hand,
                Child = new TextBlock { Text = text, Foreground = GameUi.Text, FontWeight = FontWeights.Bold, FontSize = 15 },
            };
            // 찾는 중에 머리를 누르면 찾기를 끝내고 그 탭으로 간다.
            head.MouseLeftButtonDown += (_, _) =>
            {
                if (_search.Text.Length > 0) _search.Text = "";
                SelectTab(page);
            };
            _tabs.Add((text, head, page));
            bar.Children.Add(head);
        }
        SelectTab(pages[0].Page);
        return bar;
    }

    /// <summary>그 탭의 판만 보이고 머리를 밝게 세운다. 설명 칸은 처음 글로 돌린다.</summary>
    private void SelectTab(StackPanel page)
    {
        _current = page;
        foreach (var (_, head, p) in _tabs)
        {
            bool on = ReferenceEquals(p, page);
            p.Visibility = on ? Visibility.Visible : Visibility.Hidden;
            head.Background = on ? new SolidColorBrush(Color.FromArgb(0x60, 0xFF, 0xFF, 0xFF)) : Brushes.Transparent;
            ((TextBlock)head.Child).Opacity = on ? 1 : 0.6;
        }
        _tipName.Text = "";
        _tipText.Text = Greeting;
        ShowTipImage(null);
    }

    // ── 찾기 ─────────────────────────────────────────────────────────────

    /// <summary>찾기 칸 — 줄 이름과 설명에서 찾는다.</summary>
    private readonly TextBox _search = new TextBox()
    {
        Width = 280,
        FontSize = 14,
        VerticalContentAlignment = VerticalAlignment.Center,
        Padding = new Thickness(2, 1, 2, 1),
        BorderThickness = new Thickness(2),
    }.Dark();

    /// <summary>찾은 줄 수 · 「찾는 모드가 없습니다」.</summary>
    private readonly TextBlock _hitNote = new()
    {
        Foreground = GameUi.Text, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0),
    };

    /// <summary>판들을 담은 굴림 칸과 판들의 칸 — 찾는 동안 판을 위아래로 늘어놓는다.</summary>
    private ScrollViewer _list = null!;
    private Grid _pages = null!;

    /// <summary>찾는 동안 판 밑에 세우는 「찾는 모드가 없습니다」.</summary>
    private readonly TextBlock _noHit = new()
    {
        Text = "찾는 모드가 없습니다",
        Foreground = GameUi.Text, FontSize = 14, Opacity = 0.8,
        Margin = new Thickness(12, 16, 8, 4),
        Visibility = Visibility.Collapsed,
    };

    /// <summary>
    /// 줄(또는 묶음 안 줄)마다 찾을 글 — <see cref="Watch"/> 가 이름과 설명을 적는다. 권장 단계 줄은 이름과 요약만 적는다
    /// (설명에 다른 줄 이름이 다 들어 있어 무엇을 찾든 걸린다).
    /// </summary>
    private readonly Dictionary<FrameworkElement, (string Label, string Tip)> _searchText = new();

    /// <summary>판의 줄 하나 — 혼자 선 줄이면 <c>Parts</c> 가 비고, 묶음이면 첫 칸이 머리 줄이다.</summary>
    private sealed record SearchEntry(UIElement Element, string Text, (UIElement Part, string Text)[] Parts);

    /// <summary>찾을 판 하나 — 맨 위에 탭 이름 머리를 끼워 두고 찾는 동안만 세운다.</summary>
    private sealed record SearchPage(StackPanel Page, FrameworkElement Head, SearchEntry[] Entries);

    private readonly List<SearchPage> _searchPages = [];

    /// <summary>찾는 중인지 — 굴림 칸 크기를 묶어 두었는지.</summary>
    private bool _searching;

    /// <summary>창 위의 찾기 줄 — 「찾기」 · 찾기 칸(빈 동안 안내 글) · 한/영 표시 · 찾은 수.</summary>
    private FrameworkElement SearchBar()
    {
        var hint = new TextBlock
        {
            Text = "모드 이름 · 설명으로 찾기 (Ctrl+F)",
            Foreground = GameUi.Text, Opacity = 0.45, FontSize = 13, IsHitTestVisible = false,
            Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        };
        _search.TextChanged += (_, _) =>
        {
            hint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Search();
        };
        var field = new Grid();
        field.Children.Add(_search);
        field.Children.Add(hint);
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(12, 8, 12, 0),
            Children =
            {
                new TextBlock
                {
                    Text = "찾기", Foreground = GameUi.Text, FontSize = 15, FontWeight = FontWeights.Bold,
                    Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
                },
                field,
                GameUi.ImeBadge(_search),
                _hitNote,
            },
        };
    }

    /// <summary>찾는 글을 고른다 — 대소문자 · 빈칸을 안 가린다.</summary>
    private static string Fold(string text) =>
        new(text.Where(c => !char.IsWhiteSpace(c)).Select(char.ToLowerInvariant).ToArray());

    /// <summary>그 칸 밑(자신 포함)에서 <see cref="Watch"/> 가 단 이름 · 설명을 모두 모아 지금 언어로 옮겨 고른다.</summary>
    private string TextUnder(DependencyObject node)
    {
        var parts = new List<string>();
        void Walk(DependencyObject at)
        {
            if (at is FrameworkElement element && _searchText.TryGetValue(element, out var text))
            {
                parts.Add(Local.Helpers.Lang.T(text.Label));
                parts.Add(Local.Helpers.Lang.T(text.Tip));
            }
            foreach (object child in LogicalTreeHelper.GetChildren(at))
                if (child is DependencyObject next) Walk(next);
        }
        Walk(node);
        return Fold(string.Join("\n", parts));
    }

    /// <summary>
    /// 판마다 줄을 모은다 — 판의 바로 밑 칸이 한 줄이다. 그 칸이 설명을 단 줄이 아니면서 안에 설명 단 줄을 품었으면
    /// 묶음(미니맵 · 자동 보급 · 바다 입체 효과처럼 머리 줄 밑에 들여쓴 줄)으로 보고 칸마다 따로 맞춘다.
    /// 판마다 맨 위에 탭 이름 머리를 끼워 넣는다(평소에는 접어 둔다).
    /// </summary>
    private void BuildSearchIndex()
    {
        for (int i = 0; i < _tabs.Count; i++)
        {
            var (name, _, page) = _tabs[i];
            var entries = new List<SearchEntry>();
            foreach (UIElement child in page.Children)
            {
                if (child is FrameworkElement row && !_searchText.ContainsKey(row) && row is Panel group
                    && group.Children.Count > 1 && TextUnder(group).Length > 0)
                    entries.Add(new SearchEntry(child, "",
                        [.. group.Children.Cast<UIElement>().Select(part => (part, TextUnder(part)))]));
                else
                    entries.Add(new SearchEntry(child, TextUnder(child), []));
            }

            var head = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF)),
                BorderBrush = GameUi.Edge,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(6, 2, 6, 2),
                Margin = new Thickness(0, 4, 0, 0),
                Visibility = Visibility.Collapsed,
                Child = new TextBlock { Text = name, Foreground = GameUi.Text, FontWeight = FontWeights.Bold, FontSize = 13 },
            };
            page.Children.Insert(0, head);
            // 행이 없으면 모두 한 칸에 겹친다(평소). 찾는 동안만 행을 깔아 판을 위아래로 늘어놓는다.
            Grid.SetRow(page, i);
            _searchPages.Add(new SearchPage(page, head, [.. entries]));
        }
        // 탭이 없는 판(일본어의 「폰트」)은 아예 접는다 — 찾는 동안 첫 행에 빈자리를 차지하지 않게.
        foreach (UIElement child in _pages.Children)
            if (!_tabs.Exists(t => ReferenceEquals(t.Page, child))) child.Visibility = Visibility.Collapsed;
        Grid.SetRow(_noHit, _tabs.Count);
        _pages.Children.Add(_noHit);
    }

    /// <summary>찾기 칸의 말로 줄을 거른다 — 말이 있으면 모든 탭을 가로질러 맞는 줄만, 없으면 마지막에 보던 탭으로.</summary>
    private void Search()
    {
        string query = Fold(_search.Text);
        if (query.Length == 0)
        {
            if (!_searching) return;
            _searching = false;
            _pages.RowDefinitions.Clear();
            foreach (var page in _searchPages)
            {
                page.Page.Width = ListWidth;
                page.Page.Margin = PageMargin;
                page.Head.Visibility = Visibility.Collapsed;
                foreach (var entry in page.Entries)
                {
                    entry.Element.Visibility = Visibility.Visible;
                    foreach (var (part, _) in entry.Parts) part.Visibility = Visibility.Visible;
                }
            }
            _noHit.Visibility = Visibility.Collapsed;
            _hitNote.Text = "";
            _list.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            _list.Height = double.NaN;
            _list.Width = double.NaN;
            SelectTab(_current ?? _searchPages[0].Page);
            return;
        }

        if (!_searching)
        {
            // 굴림 칸을 지금(탭 화면) 크기에 묶는다 — 찾은 줄이 많아도 창이 안 커지고 칸 안에서 굴린다.
            _searching = true;
            _list.Height = _list.ActualHeight;
            _list.Width = _list.ActualWidth;
            _list.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            // 굴림대가 설 자리만큼 판을 좁힌다 — 칸 너비를 묶었으니 안 좁히면 줄 오른쪽이 잘린다.
            double bar = SystemParameters.VerticalScrollBarWidth;
            foreach (var page in _searchPages)
            {
                page.Page.Margin = new Thickness(PageMargin.Left, PageMargin.Top, 0, PageMargin.Bottom);
                page.Page.Width = Math.Max(0, ListWidth + PageMargin.Right - bar);
            }
            foreach (var (_, head, _) in _tabs)
            {
                head.Background = Brushes.Transparent;
                ((TextBlock)head.Child).Opacity = 0.6;
            }
            _pages.RowDefinitions.Clear();
            for (int i = 0; i <= _tabs.Count; i++) _pages.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        int hits = 0;
        foreach (var page in _searchPages)
        {
            int found = 0;
            foreach (var entry in page.Entries)
            {
                if (entry.Parts.Length == 0)
                {
                    bool hit = entry.Text.Contains(query, StringComparison.Ordinal);
                    entry.Element.Visibility = hit ? Visibility.Visible : Visibility.Collapsed;
                    if (hit) found++;
                    continue;
                }
                // 묶음 — 머리 줄이 맞으면 딸린 줄까지 다, 딸린 줄만 맞으면 머리 줄과 그 줄만.
                bool headHit = entry.Parts[0].Text.Contains(query, StringComparison.Ordinal);
                int partHits = 0;
                for (int k = 0; k < entry.Parts.Length; k++)
                {
                    var (part, text) = entry.Parts[k];
                    bool hit = k == 0 || headHit || text.Contains(query, StringComparison.Ordinal);
                    part.Visibility = hit ? Visibility.Visible : Visibility.Collapsed;
                    if (k > 0 && text.Contains(query, StringComparison.Ordinal)) partHits++;
                }
                bool any = headHit || partHits > 0;
                entry.Element.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
                if (any) found += (headHit ? 1 : 0) + partHits;
            }
            page.Head.Visibility = found > 0 ? Visibility.Visible : Visibility.Collapsed;
            page.Page.Visibility = found > 0 ? Visibility.Visible : Visibility.Collapsed;
            hits += found;
        }
        _noHit.Visibility = hits == 0 ? Visibility.Visible : Visibility.Collapsed;
        _hitNote.Text = hits > 0 ? Local.Helpers.Lang.T($"{hits}개") : "";
        _list.ScrollToTop();
    }

    /// <summary>「누적 캐릭터…」 단추 — 누르면 누적 캐릭터 창(<see cref="AccCharacterDialog"/>)을 연다.</summary>
    private UIElement CumulativeButton(Options options)
    {
        var open = GameUi.PushButton("누적 캐릭터…", () => AccCharacterDialog.Show(this, options.Cumulative), 150);
        open.HorizontalAlignment = HorizontalAlignment.Left;
        open.Margin = new Thickness(0, 10, 0, 2);
        Watch(open, "누적 캐릭터",
            "원본에 없는 것입니다 — 은퇴해 누적 캐릭터로 올라간 제독(최대 10명, 원본은 5명)을 얼굴 · 이름 · 나라 · 은퇴 날짜 · 명성과 함께 늘어놓습니다."
            + " 한 사람씩 「삭제」하거나, 지우지 않고 「등장 안 함」을 켜 다음 게임부터 등장시키지 않을 수 있습니다."
            + " 지금 게임에 나와 있는 사람을 지우면 지금 게임에서도 사라지고, 세이브를 불러와도 돌아오지 않습니다."
            + " 원본은 한 사람씩 지울 수 없고, NEW GAME 에서 「등장시키지 않는다」를 고른 주인공이 은퇴할 때 다섯을 한꺼번에 지울 뿐입니다.");
        return open;
    }

    /// <summary>커스텀 BGM 켜고 끄기와 그 밑의 「곡 등록」 단추. 단추는 꺼 둔 채로도 눌린다.</summary>
    private UIElement CustomBgmControls()
    {
        var box = Toggle("커스텀 BGM", GameSettings.CustomBgmEnabled,
            on => GameSettings.CustomBgmEnabled = on,
            "원본에 없는 기능입니다 — 곡 번호마다 등록해 둔 파일이 있으면 그걸로 갈아 낍니다."
            + " 등록은 아래 「곡 등록」 단추로 합니다. 꺼도 등록은 그대로 남고, 다시 켜면 그대로 씁니다.");

        var open = GameUi.PushButton("곡 등록…", () => CustomBgmDialog.Show(this), 120);
        open.HorizontalAlignment = HorizontalAlignment.Left;
        open.Margin = new Thickness(18, 2, 0, 2);
        // 꺼 둔 채로도 연다 — 원곡과 넣은 곡을 미리 들어 보고 켤지 정할 수 있게(요청).
        Watch(open, "곡 등록", "곡 번호마다 틀 파일을 고르고, 원곡과 넣은 곡을 들어 봅니다. 커스텀 BGM 을 꺼 둔 채로도 열 수 있습니다.");

        var group = new StackPanel();
        group.Children.Add(box);
        group.Children.Add(open);
        return group;
    }

    /// <summary>커스텀 효과음 켜고 끄기와 그 밑의 「효과음 폴더 열기」 단추.</summary>
    /// <remarks>
    /// 폴더를 열 때 원본 효과음을 <c>원본</c> 폴더에 꺼내 둔다 — 번호만으로는 어느 소리인지 알 수 없어서다.
    /// 바꾸고 싶은 소리를 그 폴더에서 들어 보고, 같은 이름의 새 파일을 효과음 폴더에 넣으면 그 소리가 바뀐다.
    /// </remarks>
    private UIElement CustomSfxControls()
    {
        var box = Toggle("커스텀 효과음", GameSettings.CustomSfxEnabled,
            on => GameSettings.CustomSfxEnabled = on,
            "원본에 없는 기능입니다 — 효과음 폴더에 넣어 둔 wav 파일로 효과음을 갈아 낍니다."
            + " 아래 「효과음 폴더 열기」를 누르면 폴더가 열리고, 그 안 「원본」 폴더에 지금 효과음이 sfx-00.wav ~ sfx-49.wav 로 꺼내집니다."
            + " 바꾸고 싶은 소리를 「원본」에서 찾아 들어 보고, 같은 이름의 새 파일을 효과음 폴더(원본 폴더 바깥)에 넣으면 그 소리가 바뀝니다."
            + " 지우면 원래 소리로 돌아옵니다. 업데이트해도 폴더는 그대로 남습니다.");

        var open = GameUi.PushButton("효과음 폴더 열기", OpenSfxDirectory, 160);
        open.HorizontalAlignment = HorizontalAlignment.Left;
        open.Margin = new Thickness(18, 2, 0, 2);
        open.IsEnabled = box.IsChecked == true;
        open.Opacity = open.IsEnabled ? 1 : 0.4;
        box.Checked += (_, _) => { open.IsEnabled = true; open.Opacity = 1; };
        box.Unchecked += (_, _) => { open.IsEnabled = false; open.Opacity = 0.4; };
        Watch(open, "효과음 폴더 열기", "효과음 폴더를 열고 「원본」 폴더에 지금 효과음을 꺼내 둡니다. 커스텀 효과음을 켜야 누를 수 있습니다.");

        var group = new StackPanel();
        group.Children.Add(box);
        group.Children.Add(open);
        return group;
    }

    /// <summary>효과음 폴더를 열고, 원본 효과음을 「원본」 폴더에 꺼내 둔다.</summary>
    private void OpenSfxDirectory()
    {
        try
        {
            System.IO.Directory.CreateDirectory(Local.Helpers.SoundBank.CustomDirectory);
            int count = Local.Helpers.SoundBank.Current?.ExportOriginals() ?? 0;
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Local.Helpers.SoundBank.CustomDirectory)
            {
                UseShellExecute = true,
            });
            if (count == 0) NoticeDialog.Show(this, "원본 효과음을 꺼내지 못했습니다 — 게임 폴더의 WAVES.CDS 를 못 읽었습니다.");
        }
        catch (Exception ex)
        {
            NoticeDialog.Show(this, $"효과음 폴더를 열지 못했습니다 — {ex.Message}");
        }
    }

    // ── 권장 옵션 ────────────────────────────────────────────────────────

    /// <summary>줄 이름 → 그 줄의 체크 칸 · 고르기 칸. 권장 묶음이 이름으로 찾아 켜고 끈다.</summary>
    private readonly Dictionary<string, CheckBox> _boxes = new();
    private readonly Dictionary<string, ComboBox> _combos = new();

    /// <summary>권장 묶음을 먹이는 중 — 정보 등급을 올릴 때의 물음을 건너뛴다(묶음 설명에 이미 적혀 있다).</summary>
    private bool _presetting;

    /// <summary>권장 묶음 하나 — 켤 줄 · 끌 줄 · 고르기 칸의 자리. 여기 없는 줄은 건드리지 않는다.</summary>
    private sealed record Preset(string Name, string Summary, string[] On, string[] Off, (string Label, int Index)[] Picks);

    /// <summary>세 묶음이 다 켜는 것 — 창을 보기 좋게 하고 손을 덜 뿐, 게임 규칙과 숨은 정보는 안 건드리는 줄들.</summary>
    private static readonly string[] PresetBase =
    [
        "발견물 지도", "향상된 힌트 보기", "향상된 후원자 정보", "향상된 인물정보 목록", "아이템 창 개선",
        "캐릭터 작성 기억", "도시 자동저장",
        "자동 보급", "선원 자동 모집", "배 속도", "항해 일수", "현재 계약 힌트", "현재 힌트 목록",
        // 미니맵은 초보도 켠다(사용자, 2026-10-11) — 못 찾은 발견물과 풍향 · 해류는 고수에 남긴다.
        "미니맵", "찾은 발견물", "도시",
    ];

    /// <summary>중수부터 켜는 것 — 화면에 정보를 더 얹어 판단을 돕는 줄들.</summary>
    private static readonly string[] PresetMore =
    [
        "바람·해류 화살표", "접근 함대 정보", "기능·언어",
        "현재 함대 선박 이름", "발견물 수", "적하 시세 순위", "뭍 자동이동",
        "편리한 인벤토리", "편리한 보관함",
    ];

    /// <summary>
    /// 초보 · 중수 · 고수가 다 켜는 화면 꾸밈 — 설치하면 켜져 있는 것들이다(사용자, 2026-10-11).
    /// 「오리지널」은 이 셋을 건드리지 않는다.
    /// </summary>
    private static readonly string[] PresetLook = ["바다 입체 효과", "고해상도 바다", "리디바탕 글꼴"];

    /// <summary>어느 단계에서도 끄는 것(사용자, 2026-10-11).</summary>
    private static readonly string[] PresetNever = ["휠 확대"];

    /// <summary>고수만 켜는 것 — 절차를 건너뛰고 답을 미리 보여 빨리 찾게 하는 줄들.</summary>
    private static readonly string[] PresetFast =
    [
        "못 찾은 발견물", "풍향", "해류", "자동 도망", "자금 증가 기본", "스핑크스 퀴즈 도우미", "수에즈 운하",
    ];

    /// <summary>
    /// 「파워업키트」가 켜는 것 — 규칙을 넓히고 원본에 없던 갈래(작위 · 투자 · 특별주문 · 하드코어 따위)를 더하는 줄들(사용자, 2026-10-18).
    /// 출입 일수는 5일로 둔다. 초보 · 중수 · 고수는 이 가운데 규칙 바꾸기를 안 건드리고, 「오리지널」은 다 끈다.
    /// </summary>
    private static readonly string[] PresetPowerUp =
    [
        "중량 없음", "소지금 상한 100배", "장기 휴양 120개월", "적하 시세 순위", "배 속도", "발견물 수",
        "향상된 힌트 보기", "향상된 후원자 정보", "향상된 인물정보 목록", "부하 해고", "직업 누르면 다시 굴림",
        "향상된 NPC 이동", "추가 발견물", "도시 자동저장", "교역품별 시세", "도시 투자 성장", "조선소 특별주문",
        "새 발견물 동영상", "작위", "하드코어 모드", "제노바 · 잉글랜드 국적", "망명", "추가 선박", "향상된 연표",
        "해적 국가 나소", "여급 보고 대행", "여급 통역",
    ];

    /// <summary>
    /// 초보일수록 원본에 가깝게(규칙 · 숨은 정보는 그대로) 두되 손은 덜어 주고, 고수일수록 빨리 찾게 한다.
    /// 화면 꾸밈 셋(<see cref="PresetLook"/>) 말고의 고해상도 · 폰트 · 소리 · 실험 줄과 「중량 없음」 같은 규칙 바꾸기는 어느 묶음도 안 건드린다.
    /// </summary>
    private static readonly Preset[] Presets =
    [
        new("오리지널", "원본 그대로 즐깁니다. 아래 단계들이 켜는 옵션을 모두 끄고, 정보 등급은 기본, 출입 일수는 10일로 둡니다."
            + " 처음에는 이 단계입니다.",
            [], [.. PresetBase, .. PresetMore, .. PresetFast, .. PresetNever, .. PresetPowerUp.Except(PresetBase).Except(PresetMore)],
            [("정보 등급", 0), ("출입 일수", 9)]),
        new("초보", "원본에 가깝게 즐기되 손이 많이 가는 일만 덜어 줍니다. 발견물 지도, 미니맵(도시 · 찾은 발견물), 보기 좋은 목록 창,"
            + " 자동 보급 · 선원 자동 모집 · 도시 자동저장을 켭니다. 숨은 정보와 규칙은 원본 그대로입니다(정보 등급 기본, 출입 일수 10일).",
            [.. PresetBase, .. PresetLook], [.. PresetMore, .. PresetFast, .. PresetNever], [("정보 등급", 0), ("출입 일수", 9)]),
        new("중수", "초보 묶음에 더해 화면에 정보를 더 띄웁니다. 바람 · 해류 화살표,"
            + " 접근 함대 정보, 적하 시세 순위, 편리한 인벤토리 · 보관함, 뭍 자동이동을 켭니다. 정보 등급은 일반, 출입 일수는 5일입니다.",
            [.. PresetBase, .. PresetLook, .. PresetMore], [.. PresetFast, .. PresetNever], [("정보 등급", 1), ("출입 일수", 4)]),
        new("고수", "빨리 찾는 데 맞춥니다. 중수 묶음에 더해 미니맵에 못 찾은 발견물과 풍향 · 해류까지 찍고, 자동 도망 · 자금 증가 기본 ·"
            + " 스핑크스 퀴즈 도우미 · 수에즈 운하를 켭니다. 정보 등급은 상세, 출입 일수는 1일입니다."
            + " 스스로 알아내는 재미는 줄어듭니다.",
            [.. PresetBase, .. PresetLook, .. PresetMore, .. PresetFast], PresetNever, [("정보 등급", 2), ("출입 일수", 0)]),
        new("파워업키트", "원본 게임에 규칙과 갈래를 더해 즐깁니다. 중량 없음 · 소지금 상한 100배 · 장기 휴양 120개월,"
            + " 적하 시세 순위 · 교역품별 시세 · 도시 투자 성장 · 조선소 특별주문, 작위 · 부하 해고 · 직업 누르면 다시 굴림,"
            + " 추가 발견물 · 추가 선박 · 새 발견물 동영상 · 향상된 NPC 이동, 보기 좋은 목록 창(힌트 · 후원자 · 인물정보), 배 속도 · 발견물 수,"
            + " 도시 자동저장, 하드코어 모드를 켭니다. 출입 일수는 5일입니다. 이미 켜 둔 다른 옵션은 그대로 둡니다."
            + " 새 주인공은 제노바 · 잉글랜드 국적도 고를 수 있고, 리스본 · 세비야 · 런던 왕궁과 제노바 총독부에서 망명할 수 있습니다."
            + " 바하마에 해적 공화국의 나소도 나타납니다. 친해진 여급에게 후원자 보고를 맡길 수도 있습니다(여급 보고 대행)."
            + " 말이 안 통하는 여급과는 부관 · 통역이 통역해 줍니다(여급 통역).",
            // 켜기만 하고 끄는 것은 없다 — 이미 켜 둔 옵션은 그대로 둔다(사용자, 2026-10-18).
            PresetPowerUp, [],
            [("출입 일수", 4)]),
    ];

    /// <summary>권장 판 — 안내 글과 묶음 고르기(라디오 넷 — 오리지널 · 초보 · 중수 · 고수). 고르면 다른 탭의 줄들이 그 묶음대로 바뀐다.</summary>
    private void PresetControls(StackPanel page)
    {
        page.Children.Add(new TextBlock
        {
            Text = "권장 옵션",
            Foreground = GameUi.Text, FontWeight = FontWeights.Bold, FontSize = 15,
            Margin = new Thickness(0, 8, 0, 4),
        });
        page.Children.Add(new TextBlock
        {
            Text = "하나를 고르면 다른 탭의 옵션이 그 단계에 맞게 한꺼번에 켜지고 꺼집니다.",
            Foreground = GameUi.Text, FontSize = 13, LineHeight = 19, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8),
        });

        var radios = new RadioButton[Presets.Length];
        bool undoing = false;
        for (int i = 0; i < Presets.Length; i++)
        {
            int index = i;
            var pick = Presets[i];
            var radio = new RadioButton
            {
                Content = pick.Name, GroupName = "ModPreset",
                IsChecked = GameSettings.ModPreset == index,
                Foreground = GameUi.Text, FontWeight = FontWeights.Bold, FontSize = 15,
                Margin = new Thickness(0, 6, 0, 2),
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            // 처음 채운 뒤에 건다 — 창을 열 때 지난번에 고른 묶음을 다시 먹이지 않는다(그 뒤 손으로 바꾼 줄이 되돌아간다).
            radio.Checked += (_, _) =>
            {
                if (undoing) return;
                // 지난번 묶음을 고른 뒤 손으로 바꾼 줄이 있으면 먼저 묻는다 — 새 묶음이 그 줄들을 제 값으로 덮는다.
                int before = Math.Clamp(GameSettings.ModPreset, 0, Presets.Length - 1);
                var changed = Strayed(Presets[before]);
                if (changed.Count > 0 && !ConfirmDialog.Ask(this,
                        $"직접 바꾼 옵션이 있습니다({string.Join(", ", changed.Take(4))}{(changed.Count > 4 ? $" 외 {changed.Count - 4}개" : "")}).\n"
                        + $"「{pick.Name}」{GameUi.Josa(pick.Name, "을", "를")} 고르면 그 단계의 설정값으로 바뀝니다."
                        + (index == PowerUpPreset ? " 또한 파워업키트의 옵션들은 파워업키트에서는 끌 수 없습니다." : "")
                        + " 바꾸시겠습니까?", "권장 옵션"))
                {
                    undoing = true;
                    try { radios[before].IsChecked = true; }
                    finally { undoing = false; }
                    return;
                }
                GameSettings.ModPreset = index;
                Apply(pick);
                LockPowerUp(index == PowerUpPreset);
                if (index == PowerUpPreset)
                    NoticeDialog.Show(this, "파워업키트를 골랐습니다.\n\n"
                        + "다음 모드가 켜지고, 파워업키트인 동안은 끌 수 없습니다.\n"
                        + string.Join(", ", PresetPowerUp.Select(Local.Helpers.Lang.T)) + "\n\n"
                        + "출입 일수는 5일로 맞춥니다. 권장 탭에서 다른 단계를 고르면 다시 끌 수 있습니다.", "파워업키트");
            };
            radios[i] = radio;
            Watch(radio, "권장 옵션 — " + pick.Name, pick.Summary
                + (pick.On.Length > 0 ? "\n\n켜는 것: " + string.Join(", ", pick.On) : "")
                + (pick.Off.Length > 0 ? "\n\n끄는 것: " + string.Join(", ", pick.Off) : ""));
            // 찾기는 단계 이름과 요약으로만 — 켜고 끄는 줄 이름까지 넣으면 무엇을 찾든 걸린다.
            _searchText[radio] = (pick.Name, pick.Summary);
            page.Children.Add(radio);
        }

        page.Children.Add(new TextBlock
        {
            Text = "고른 뒤에도 각 탭에서 하나씩 바꿀 수 있습니다. 「바다 입체 효과」 · 「고해상도 바다」 · 「리디바탕 글꼴」은 초보 · 중수 · 고수가 함께 켭니다."
                 + " 그 밖의 고해상도 · 폰트 · 소리 · 실험 옵션은 어느 단계도 건드리지 않습니다."
                 + " 「중량 없음」 같은 규칙 바꾸기는 「파워업키트」가 켜고 「오리지널」이 끕니다.",
            Foreground = GameUi.Text, Opacity = 0.8, FontSize = 12, LineHeight = 18, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 12, 0, 0),
        });
    }

    /// <summary>「파워업키트」의 차례 — <see cref="Presets"/> 의 맨 뒤다.</summary>
    private const int PowerUpPreset = 4;

    /// <summary>파워업키트 묶음을 잠갔는지 — 잠긴 동안 그 줄들은 끌 수 없다.</summary>
    private bool _powerUpLocked;

    /// <summary>
    /// 파워업키트 묶음을 잠그거나 푼다 — 잠그면 그 줄들을 켜고 조금 흐리게 둔다. 줄을 막아 두지(IsEnabled) 않는 것은
    /// 막힌 줄은 커서를 받지 않아 오른쪽 설명이 안 뜨기 때문이다 — 대신 누름을 삼키고 알린다(<see cref="Toggle"/>).
    /// </summary>
    private void LockPowerUp(bool on)
    {
        _powerUpLocked = on;
        foreach (string label in PresetPowerUp)
        {
            if (!_boxes.TryGetValue(label, out var box)) continue;
            if (on && box.IsChecked != true) box.IsChecked = true;
            box.Opacity = on ? 0.75 : 1;
        }
    }

    /// <summary>그 줄이 지금 파워업키트로 잠겨 있는지.</summary>
    private bool LockedByPowerUp(string label) => _powerUpLocked && PresetPowerUp.Contains(label);

    /// <summary>잠긴 줄을 끄려 할 때 알린다.</summary>
    private void TellLocked() =>
        NoticeDialog.Show(this, "파워업키트에서는 이 모드를 끌 수 없습니다.\n권장 탭에서 다른 단계를 고르면 끌 수 있습니다.", "파워업키트");

    /// <summary>그 묶음을 고른 뒤 손으로 바꿔 묶음과 달라진 줄들의 이름.</summary>
    private List<string> Strayed(Preset pick)
    {
        var names = new List<string>();
        foreach (string label in pick.On)
            if (_boxes.TryGetValue(label, out var box) && box.IsChecked != true) names.Add(label);
        foreach (string label in pick.Off)
            if (_boxes.TryGetValue(label, out var box) && box.IsChecked == true) names.Add(label);
        foreach (var (label, index) in pick.Picks)
            if (_combos.TryGetValue(label, out var combo) && combo.SelectedIndex != index) names.Add(label);
        return names;
    }

    /// <summary>묶음을 먹인다 — 줄의 체크 칸을 바꿔 그 줄의 손(설정 적기 · 지도에 곧바로 먹이기)이 그대로 돌게 한다.</summary>
    private void Apply(Preset pick)
    {
        _presetting = true;
        try
        {
            foreach (string label in pick.On)
                if (_boxes.TryGetValue(label, out var box)) box.IsChecked = true;
            foreach (string label in pick.Off)
                if (_boxes.TryGetValue(label, out var box)) box.IsChecked = false;
            foreach (var (label, index) in pick.Picks)
                if (_combos.TryGetValue(label, out var combo) && index < combo.Items.Count) combo.SelectedIndex = index;
        }
        finally { _presetting = false; }
    }

    /// <summary>그 줄의 설명을 오른쪽 칸에 건다. 커서가 떠나도 마지막 것을 남긴다.</summary>
    /// <param name="images">글 밑에 차례로 붙일 그림 파일 이름들(<c>asset/ui/tip/</c>). 없어도 된다.</param>
    private readonly Dictionary<string, Action> _tipShows = [];

    /// <summary>화면 밖 시험(<c>CDS_DIALOG=mod:tab:&lt;탭&gt;[:&lt;항목&gt;]</c>) — 그 탭을 누르고 그 줄에 커서를 올린 것처럼 한다.</summary>
    internal void ShowTabForTest(string tab, string? row)
    {
        if (_tabs.FirstOrDefault(t => t.Name == tab).Page is { } page) SelectTab(page);
        if (row != null && _tipShows.TryGetValue(row, out var show)) show();
    }

    private void Watch(FrameworkElement row, string label, string tip, IReadOnlyList<string>? images = null)
    {
        void Show()
        {
            _tipName.Text = label;
            _tipText.Text = tip;
            ShowTipImage(images);
        }

        _searchText[row] = (label, tip);
        row.MouseEnter += (_, _) => Show();
        _tipShows[label] = Show;
        row.GotKeyboardFocus += (_, _) => Show();
        row.PreviewMouseLeftButtonDown += (_, _) => Show();
    }

    /// <summary>탭 안 묶음의 머리 줄(「지도」 탭의 「세계지도」 · 「미니맵」) — 밑에 오는 줄들이 이 묶음에 든다.</summary>
    private static Border GroupHead(string title) => new()
    {
        Background = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)),
        BorderBrush = GameUi.Edge,
        BorderThickness = new Thickness(0, 0, 0, 1),
        Padding = new Thickness(6, 2, 6, 2),
        Margin = new Thickness(0, 10, 0, 0),
        Child = new TextBlock { Text = title, Foreground = GameUi.Text, FontWeight = FontWeights.Bold, FontSize = 14 },
    };

    /// <summary>켜고 끄는 줄 하나.</summary>
    private CheckBox Toggle(string label, bool on, Action<bool> set, string tip, IReadOnlyList<string>? images = null)
    {
        var box = new CheckBox
        {
            Content = label,
            IsChecked = on,
            Foreground = GameUi.Text,
            FontWeight = FontWeights.Bold,
            FontSize = 15,
            Margin = new Thickness(0, 8, 0, 2),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        box.Checked += (_, _) => set(true);
        box.Unchecked += (_, _) => set(false);
        _boxes[label] = box;
        Watch(box, label, tip, images);
        // 파워업키트로 잠긴 줄은 누름 · 스페이스를 삼킨다 — 설명은 위 Watch 가 먼저 띄운다.
        box.PreviewMouseLeftButtonDown += (_, e) => { if (LockedByPowerUp(label)) { e.Handled = true; TellLocked(); } };
        box.PreviewKeyDown += (_, e) => { if (e.Key == Key.Space && LockedByPowerUp(label)) { e.Handled = true; TellLocked(); } };
        return box;
    }

    /// <summary>바다 입체 효과 켜기와 그 밑의 밝기 막대. 끄면 막대도 흐려진다.</summary>
    private UIElement SeaControls(Options options)
    {
        var box = Toggle("바다 입체 효과", options.SeaOn(), options.SetSea,
            "원본에 없는 덧그림입니다 — 바다에 움직이는 물결 굴곡과 햇빛 반짝임을 얹고, 해안에서 멀수록 깊은 색으로,"
            + " 해안선에는 흰 물보라를 칩니다. 지도를 키울수록 물결이 또렷합니다. 켜 둔 동안은 화면을 계속 다시 그립니다.");

        var value = new TextBlock { Width = 48, Foreground = GameUi.Text, VerticalAlignment = VerticalAlignment.Center };
        var slider = new Slider
        {
            Minimum = 0.6, Maximum = 1.6, TickFrequency = 0.05, IsSnapToTickEnabled = true,
            Width = SliderWidth, Margin = new Thickness(18, 0, 0, 0),
            IsEnabled = box.IsChecked == true,
            Value = Math.Clamp(options.SeaBrightness(), 0.6, 1.6),
        };
        void ShowValue() => value.Text = $"{slider.Value:P0}";
        slider.ValueChanged += (_, _) => { ShowValue(); options.SetSeaBrightness(slider.Value); };
        box.Checked += (_, _) => slider.IsEnabled = true;
        box.Unchecked += (_, _) => slider.IsEnabled = false;
        ShowValue();

        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 2) };
        line.Children.Add(new TextBlock
        {
            Text = "밝기", Width = 64, Foreground = GameUi.Text, Margin = new Thickness(18, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });
        line.Children.Add(slider);
        line.Children.Add(value);
        Watch(line, "바다 밝기", "바다 입체 효과의 밝기입니다. 85% 에서 시작하고 60~160% 사이로 고릅니다. 효과를 켜야 조절할 수 있습니다.");

        var group = new StackPanel();
        group.Children.Add(box);
        group.Children.Add(line);
        return group;
    }

    /// <summary>
    /// 도시 그림 업스케일링 켜기와 그 밑의 진행 줄 — 뒤에서 키우는 동안 게임이 느려질 수 있어 얼마나 남았는지 보인다(요청).
    /// 창이 떠 있는 동안 1초마다 <see cref="Local.Helpers.CityUpscale.Progress"/> 를 읽는다.
    /// </summary>
    private UIElement CityUpscaleControls()
    {
        var box = Toggle("도시 그림 업스케일링", GameSettings.CityPicUpscale,
            on =>
            {
                GameSettings.CityPicUpscale = on;
                if (on) WorldMapWindow.Current?.StartCityUpscale();
            },
            "원본에 없는 것입니다 — 도시 그림을 원본 400x320 도트 대신, 업스케일 모델(Rebout Blend 4x)로 네 배 키운 그림으로 그립니다."
            + " 건물 윤곽이 매끈해지고 시가지 · 땅의 잔무늬는 붓질처럼 풀립니다. 켜면 미리 키워 둔 그림을 뒤에서 한 장씩 받습니다(한 장에 3~4MB, 모두 800MB 쯤 — 입항한 도시를 먼저 받습니다)."
            + " 받을 수 없는 그림(커스텀 팩 따위)만 이 PC 에서 게임을 켜 둔 동안 뒤에서 한 장씩 만들어 쌓아 둡니다(한 장에 수십 초,"
            + " 처음 만들 때 모델 64MB 를 받습니다). 다 되면 그 자리에서 바뀝니다."
            + " 만드는 동안 게임이 느려질 수 있습니다 — 끄면 멈추고, 다시 켜면 남은 것부터 이어서 만듭니다. 진행은 아래 줄에 보입니다."
            + " 「도시 그림 크게」와 함께 쓰면 좋습니다.");

        const double barWidth = 220;
        var fill = new Border { Width = 0, HorizontalAlignment = HorizontalAlignment.Left, Background = GameUi.DarkFieldSelect };
        var bar = new Border
        {
            Width = barWidth, Height = 8, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 0),
            Background = GameUi.DarkFieldFill,
            BorderBrush = GameUi.DarkFieldEdge, BorderThickness = new Thickness(1),
            Child = fill,
        };
        var text = new TextBlock
        {
            Foreground = GameUi.Text, Opacity = 0.8, FontSize = 13, Margin = new Thickness(0, 3, 0, 0),
            TextWrapping = TextWrapping.Wrap,
        };
        var line = new StackPanel { Margin = new Thickness(22, 0, 0, 4) };
        line.Children.Add(bar);
        line.Children.Add(text);
        Watch(line, "도시 그림 업스케일링 진행",
            "뒤에서 키운 도시 그림 수입니다. 이미 만들어 둔 그림도 셉니다. 끄면 멈추고, 다시 켜면 남은 것부터 이어서 만듭니다.");

        void Refresh()
        {
            bool on = box.IsChecked == true;
            line.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (!on) return;
            var p = Local.Helpers.CityUpscale.Progress;
            double ratio = p.Total > 0 ? Math.Clamp((double)p.Checked / p.Total, 0, 1) : 0;
            fill.Width = (barWidth - 2) * ratio;
            text.Text = p switch
            {
                { Downloading: true } => Local.Helpers.Lang.T("모델(64MB)을 받는 중입니다..."),
                { Failed: true } => Local.Helpers.Lang.T("모델을 열지 못했습니다."),
                { Total: 0 } => Local.Helpers.Lang.T("게임을 시작하면 뒤에서 받기 시작합니다."),
                { Filling: true } => Local.Helpers.Lang.T($"{p.Checked}/{p.Total}장 · 이번에 {p.Made}장 받음 · 만듦")
                    + (Local.Helpers.CityUpscale.OnGpu is { } gpu ? (gpu ? " · GPU" : " · CPU") : "")
                    + (Local.Helpers.CityUpscale.Fetching ? Local.Helpers.Lang.T(" — 받는 중")
                       : p.Busy ? Local.Helpers.Lang.T(" — 만드는 중(게임이 느려질 수 있습니다)") : ""),
                _ when p.Checked >= p.Total => Local.Helpers.Lang.T($"{p.Total}장 모두 준비됐습니다."),
                _ => Local.Helpers.Lang.T($"{p.Checked}/{p.Total}장 · 멈춤"),
            };
        }

        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => Refresh();
        box.Checked += (_, _) => Refresh();
        box.Unchecked += (_, _) => Refresh();
        line.Loaded += (_, _) => { Refresh(); timer.Start(); };
        Closed += (_, _) => timer.Stop();
        Refresh();

        var group = new StackPanel();
        group.Children.Add(box);
        group.Children.Add(line);
        return group;
    }

    /// <summary>
    /// 초상화 업스케일링 켜기와 그 밑의 받기 진행 줄 — 도시 그림 업스케일링처럼 미리 키운 그림을 받는다(<see cref="Local.Helpers.PortraitUpscale"/>).
    /// </summary>
    private UIElement PortraitUpscaleControls()
    {
        var box = Toggle("초상화 업스케일링", GameSettings.PortraitUpscale,
            on =>
            {
                GameSettings.PortraitUpscale = on;
                if (on) Local.Helpers.PortraitUpscale.Start(retry: true);
            },
            "원본에 없는 것입니다 — 인물 초상화를 원본 80x96 도트 대신, 업스케일 모델(Rebout Blend 4x)로 네 배 키운 그림으로 겁니다."
            + " 켜면 미리 키워 둔 그림을 뒤에서 받습니다(모두 90MB 쯤). 넣거나 바꾼 얼굴은 도트 그대로입니다."
            + " 이미 떠 있는 얼굴은 창을 다시 열면 바뀝니다.");

        var text = new TextBlock
        {
            Foreground = GameUi.Text, Opacity = 0.8, FontSize = 13, Margin = new Thickness(22, 0, 0, 4),
            TextWrapping = TextWrapping.Wrap,
        };

        void Refresh()
        {
            bool on = box.IsChecked == true;
            text.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (!on) return;
            var p = Local.Helpers.PortraitUpscale.Progress;
            text.Text = p switch
            {
                { Total: > 0 } when p.Got >= p.Total => Local.Helpers.Lang.T($"{p.Total}장 모두 준비됐습니다."),
                { Running: true, Total: > 0 } => Local.Helpers.Lang.T($"{p.Got}/{p.Total}장 — 받는 중"),
                { Running: true } => Local.Helpers.Lang.T("목록을 받는 중입니다…"),
                { Failed: true } => Local.Helpers.Lang.T("그림을 받지 못했습니다. 다시 켜면 이어서 받습니다."),
                _ => Local.Helpers.Lang.T($"{p.Got}/{p.Total}장 · 멈춤"),
            };
        }

        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => Refresh();
        box.Checked += (_, _) => Refresh();
        box.Unchecked += (_, _) => Refresh();
        text.Loaded += (_, _) => { Refresh(); timer.Start(); };
        Closed += (_, _) => timer.Stop();
        if (GameSettings.PortraitUpscale) Local.Helpers.PortraitUpscale.Start();
        Refresh();

        var group = new StackPanel();
        group.Children.Add(box);
        group.Children.Add(text);
        return group;
    }

    /// <summary>자동 보급 켜기와 그 밑의 양 고르기(10일분 · 최대). 끄면 고르기도 흐려진다.</summary>
    private UIElement AutoSupplyControls()
    {
        var box = Toggle("자동 보급", GameSettings.AutoSupply,
            on => GameSettings.AutoSupply = on,
            "원본에 없는 것입니다 — 항구에서 「출항」을 누를 때 물과 식량을 저절로 사 싣습니다. 양은 아래에서 고릅니다."
            + " 값은 보급 창과 같은 그 항구 시세이고, 용량·중량·소지금이 모자라면 들어가는 데까지만 싣습니다."
            + " 짐이 차서 못 실으면 그냥 넘어가니, 출항 물음에 뜨는 항해 일수를 보고 손으로 보급하면 됩니다. 산 것은 아래 띠로 알립니다.");

        RadioButton Pick(string label, bool max, string tip)
        {
            var radio = new RadioButton
            {
                Content = label, GroupName = "AutoSupplyAmount",
                IsChecked = GameSettings.AutoSupplyMax == max,
                IsEnabled = box.IsChecked == true,
                Foreground = GameUi.Text, FontSize = 14,
                Margin = new Thickness(0, 0, 16, 0),
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            radio.Checked += (_, _) => GameSettings.AutoSupplyMax = max;
            box.Checked += (_, _) => radio.IsEnabled = true;
            box.Unchecked += (_, _) => radio.IsEnabled = false;
            Watch(radio, "자동 보급 — " + label, tip);
            return radio;
        }

        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 0, 0, 2) };
        line.Children.Add(Pick("10일분", false,
            "물이나 식량이 10일분이 안 될 때 10일분까지 채웁니다. 보급 창의 「10일분」과 같은 셈(선원 수만큼의 통)입니다."));
        line.Children.Add(Pick("최대", true,
            "보급 창의 「최대」처럼 물과 식량을 같은 통 수로, 용량·중량·소지금이 닿는 데까지 채웁니다. 이미 실린 것을 덜어 내지는 않습니다."));

        var group = new StackPanel();
        group.Children.Add(box);
        group.Children.Add(line);
        return group;
    }

    /// <summary>고해상도 바다 켜기와 그 밑의 해류 결 막대. 끄면 막대도 흐려진다.</summary>
    private UIElement HiResSeaControls(Options options)
    {
        var box = Toggle("고해상도 바다", options.HiResSeaOn(), options.SetHiResSea,
            "원본에 없는 덧그림입니다 — 지도를 키웠을 때(칸이 화면 네 점보다 클 때) 바다를 원본 16x16 타일 대신 화면 해상도로"
            + " 새로 그리고, 해안선을 계단 대신 곡선으로 다듬습니다. 바다 색은 원본 타일의 물 색을 따르고, 뭍은 원본 그대로입니다."
            + " 「바다 입체 효과」와 함께 켜면 그 위에 물결 빛이 얹힙니다.");

        var value = new TextBlock { Width = 48, Foreground = GameUi.Text, VerticalAlignment = VerticalAlignment.Center };
        var slider = new Slider
        {
            Minimum = 0, Maximum = 1, TickFrequency = 0.05, IsSnapToTickEnabled = true,
            Width = SliderWidth, Margin = new Thickness(18, 0, 0, 0),
            IsEnabled = box.IsChecked == true,
            Value = Math.Clamp(options.SeaFlowAmount(), 0, 1),
        };
        void ShowValue() => value.Text = $"{slider.Value:P0}";
        slider.ValueChanged += (_, _) => { ShowValue(); options.SetSeaFlowAmount(slider.Value); };
        box.Checked += (_, _) => slider.IsEnabled = true;
        box.Unchecked += (_, _) => slider.IsEnabled = false;
        ShowValue();

        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 2) };
        line.Children.Add(new TextBlock
        {
            Text = "해류 결", Width = 64, Foreground = GameUi.Text, Margin = new Thickness(18, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });
        line.Children.Add(slider);
        line.Children.Add(value);
        Watch(line, "해류 결", "고해상도 바다에서 해류를 보이는 결과 띠의 짙기입니다. 해류가 흐르는 쪽으로 결이 늘어지고 셀수록 또렷합니다."
            + " 0% 면 잔물결만 해류를 따라 흐르고 결은 생기지 않습니다. 고해상도 바다를 켜야 조절할 수 있습니다.");

        var group = new StackPanel();
        group.Children.Add(box);
        group.Children.Add(line);
        return group;
    }

    private UIElement MiniMapControls(Options options)
    {
        var box = Toggle("미니맵", options.MiniMapOn(), options.SetMiniMap,
            "항해·뭍 이동 중에 발견물 지도를 지도 오른쪽 아래에 작게 띄웁니다. 배를 가운데 두고 따라갑니다."
            + " 아래에서 표식마다 켜고 끕니다.");

        var value = new TextBlock
        {
            Width = 48,
            Foreground = GameUi.Text,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var slider = new Slider
        {
            Minimum = 0.1,
            Maximum = 1.0,
            TickFrequency = 0.1,
            IsSnapToTickEnabled = true,
            Width = SliderWidth,
            Margin = new Thickness(18, 0, 0, 0),
            IsEnabled = box.IsChecked == true,
            Value = Math.Clamp(options.MiniMapOpacity(), 0.1, 1.0),
        };
        void ShowValue() => value.Text = $"{slider.Value:P0}";
        slider.ValueChanged += (_, _) =>
        {
            ShowValue();
            options.SetMiniMapOpacity(slider.Value);
        };
        box.Checked += (_, _) => slider.IsEnabled = true;
        box.Unchecked += (_, _) => slider.IsEnabled = false;
        ShowValue();

        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 2) };
        line.Children.Add(new TextBlock
        {
            Text = "투명도",
            Width = 64,
            Foreground = GameUi.Text,
            Margin = new Thickness(18, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });
        line.Children.Add(slider);
        line.Children.Add(value);
        Watch(line, "미니맵 투명도", "미니맵을 켠 상태에서 투명도를 조절합니다. 체크를 끄면 조절할 수 없습니다.");

        // 표식 크기 — 발견물 · 도시 점.
        var sizeValue = new TextBlock { Width = 48, Foreground = GameUi.Text, VerticalAlignment = VerticalAlignment.Center };
        var sizeSlider = new Slider
        {
            Minimum = 1.0,
            Maximum = 5.0,
            TickFrequency = 0.5,
            IsSnapToTickEnabled = true,
            Width = SliderWidth,
            Margin = new Thickness(18, 0, 0, 0),
            Value = GameSettings.MiniMapMarkSize,
        };
        void ShowSize() => sizeValue.Text = $"{sizeSlider.Value:0.0}";
        sizeSlider.ValueChanged += (_, _) =>
        {
            ShowSize();
            GameSettings.MiniMapMarkSize = sizeSlider.Value;
        };
        ShowSize();
        var sizeLine = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 2) };
        sizeLine.Children.Add(new TextBlock
        {
            Text = "표식 크기",
            Width = 64,
            Foreground = GameUi.Text,
            Margin = new Thickness(18, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });
        sizeLine.Children.Add(sizeSlider);
        sizeLine.Children.Add(sizeValue);
        Watch(sizeLine, "미니맵 표식 크기", "발견물 · 도시 점의 크기를 조절합니다. 기본은 2.5 입니다.");

        var group = new StackPanel();
        group.Children.Add(box);
        group.Children.Add(line);
        group.Children.Add(SliderLine("올림 투명도", 0.05, 1.0, 0.05, GameSettings.MiniMapHoverOpacity, v => $"{v:P0}",
            v => GameSettings.MiniMapHoverOpacity = v,
            "미니맵 올림 투명도", "마우스를 올렸거나 배가 미니맵 밑에 들어갔을 때의 투명도입니다."));
        group.Children.Add(SliderLine("크기", 0.5, 2.5, 0.1, GameSettings.MiniMapScale, v => $"{v:P0}",
            v => GameSettings.MiniMapScale = v,
            "미니맵 크기", "미니맵 창의 크기입니다. 키우면 더 넓은 곳이 보입니다."));
        group.Children.Add(SliderLine("배율", 1.0, 4.0, 0.25, GameSettings.MiniMapZoom, v => $"{v:0.##}x",
            v => GameSettings.MiniMapZoom = v,
            "미니맵 배율", "미니맵에 보이는 지도의 확대 배율입니다. 낮추면 더 넓은 곳이 작게 보입니다. 기본은 2 입니다."));
        group.Children.Add(sizeLine);
        group.Children.Add(SliderLine("내 표식 크기", 2.0, 12.0, 0.5, GameSettings.MiniMapShipSize, v => $"{v:0.0}",
            v => GameSettings.MiniMapShipSize = v,
            "미니맵 내 표식 크기", "내 자리를 가리키는 파란 점의 크기입니다. 기본은 5.0 입니다."));
        return group;
    }

    /// <summary>굴림대 줄 하나 — 이름 · 굴림대 · 값. 옮기면 곧바로 설정에 남긴다.</summary>
    private UIElement SliderLine(string label, double min, double max, double tick, double start,
                                 Func<double, string> show, Action<double> set, string tipName, string tip)
    {
        var value = new TextBlock { Width = 48, Foreground = GameUi.Text, VerticalAlignment = VerticalAlignment.Center };
        var slider = new Slider
        {
            Minimum = min,
            Maximum = max,
            TickFrequency = tick,
            IsSnapToTickEnabled = true,
            Width = SliderWidth,
            Margin = new Thickness(4, 0, 0, 0),
            Value = start,
        };
        value.Text = show(slider.Value);
        slider.ValueChanged += (_, _) =>
        {
            value.Text = show(slider.Value);
            set(slider.Value);
        };
        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 2) };
        line.Children.Add(new TextBlock
        {
            Text = label,
            Width = 78,
            Foreground = GameUi.Text,
            Margin = new Thickness(18, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });
        line.Children.Add(slider);
        line.Children.Add(value);
        Watch(line, tipName, tip);
        return line;
    }

    /// <summary>고르는 줄 하나 — 이름과 펼침 상자. 고르면 곧바로 설정에 남긴다.</summary>
    /// <param name="allow">바꾸기 전에 묻는다(전 자리, 새 자리) — 거짓이면 전 자리로 되돌린다. 없으면 안 묻는다.</param>
    private UIElement Select(string label, IReadOnlyList<string> items, int selected,
                             Action<int> set, string tip, Func<int, int, bool>? allow = null)
    {
        var line = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 8, 0, 2),
        };
        line.Children.Add(new TextBlock
        {
            Text = label,
            Width = 64,
            Foreground = GameUi.Text,
            FontWeight = FontWeights.Bold,
            FontSize = 15,
            VerticalAlignment = VerticalAlignment.Center,
        });

        var box = new ComboBox
        {
            Width = 160,
            Margin = new Thickness(6, 0, 6, 0),
            Padding = new Thickness(6, 3, 6, 3),
            FontWeight = FontWeights.Bold,
            FontSize = 14,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        foreach (string item in items) box.Items.Add(item);
        box.SelectedIndex = Math.Clamp(selected, 0, items.Count - 1);
        _combos[label] = box;
        int kept = box.SelectedIndex;
        bool reverting = false;
        box.SelectionChanged += (_, _) =>
        {
            if (reverting || box.SelectedIndex < 0) return;
            if (!_presetting && allow != null && !allow(kept, box.SelectedIndex))
            {
                reverting = true;
                box.SelectedIndex = kept;
                reverting = false;
                return;
            }
            kept = box.SelectedIndex;
            set(kept);
        };

        line.Children.Add(box);
        Watch(line, label, tip);
        Watch(box, label, tip);
        return line;
    }

    /// <remarks>
    /// 도시 창이 떠 있으면 <b>그 창</b>을 주인으로 삼는다. 쪽지(기능·언어 · 계약 힌트 · 함대)를 켜면 도시 창에
    /// 딸린 창이 새로 뜨면서 도시 창 무리가 위로 올라오는데, 바다 지도에 딸려 있으면 모드 창이 도시 그림 뒤로 빠졌다.
    /// </remarks>
    public static void Show(Window owner, Options options)
    {
        var city = owner.OwnedWindows.OfType<CityPicView>().FirstOrDefault(w => w.IsVisible);
        new ModDialog(options) { Owner = city ?? owner }.ShowDialog();
    }
}
