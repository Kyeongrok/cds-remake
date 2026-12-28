using System.IO;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows;
using CdsHelper.Game.Engine;
using CdsHelper.Game.Engine.Inn;
using CdsHelper.Game.Engine.Market;
using CdsHelper.Game.Local.Helpers;
using CdsHelper.Game.Engine.Models;
using CdsHelper.Support.Local.Helpers;
using CdsHelper.Support.Local.Models;
using CdsHelper.Support.Local.Settings;
using CdsHelper.Game.Engine.Menu;
using CdsHelper.Game.Engine.Town;
using CdsHelper.Game.Local.Settings;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 입항한 도시의 그림(CITYCG.CDS)을 지도 한가운데에 띄운다. 원본처럼 건물(항구·조선소)을
/// 누르면 그 건물의 명령 창이 열린다.
/// </summary>
/// <remarks>
/// 물음창들과 같은 수를 쓴다 — 창(HWND)을 따로 쓰므로 D3D 자식 창 위에
/// 제대로 뜬다(airspace 를 안 탄다). 그림은 400x320 도트 그림이라 정수배로만 늘린다.
///
/// 건물 자리·이름·가르치는 기능은 게임 EXE 의 건물 표(<see cref="CityBuildingTable"/>)에서
/// 그대로 온다. 표에 항구가 없는데 함대가 닻을 내린 도시라면 그림 아무 데나 눌러도 항구 명령 창이
/// 열리게 해 두었다 — 배를 두고 갇히지 않게 하는 비상구다. 뭍 마을은 성문으로 나선다.
/// </remarks>
public sealed class CityPicView : GameWindow, ITownScreen, IGateStage
{
    /// <summary>건물 이름표와 명령 창을 얹는 자리. 그림과 같은 격자 칸에 둔다.</summary>
    private readonly Canvas _layer = new();

    /// <summary>금테 · 그림 · 파란 막을 겹쳐 담는 틀. 동그란 애니메이션은 막보다 위인 여기에 얹는다.</summary>
    private Grid _frameBox = null!;

    /// <summary>
    /// 도시 창 <b>옆</b>에 따로 띄우는 내 함대 쪽지 — 배마다 한 줄 「배 이름(선체)」.
    /// 게임 화면에는 없는 덧그림이라 그림을 가리지 않게 창 밖에 두고, 끌어 옮길 수 있다.
    /// </summary>
    private FleetLabelWindow? _shipNote;

    /// <summary>현재 힌트 쪽지. 함대 쪽지와 별도 창으로 아래에 붙인다.</summary>
    private FleetLabelWindow? _hintNote;
    /// <summary>발견물 수 쪽지 — 모드 「발견물 수」를 켜면 선다.</summary>
    private FleetLabelWindow? _foundNote;

    /// <summary>기능·언어 쪽지. 개발 창에서 켜 두었을 때만 뜬다(<see cref="GameSettings.ShowSkillOverlay"/>).</summary>
    private SkillOverlayWindow? _skillNote;

    /// <summary>쪽지 글자 크기 — 함대 쪽지와 같게 그림 배율을 따른다.</summary>
    private double _noteFontSize = 13;

    /// <summary>
    /// 사건이 도는 동안 그림을 덮는 <b>파란 막</b>.
    /// </summary>
    /// <remarks>
    /// 발견을 보고하는 동안 게임 화면이 파래진다 — 바다에서 발견할 때 지도가 파래지는 것과
    /// 같은 몫이고(<see cref="Rendering.WorldMapHost.Shaded"/>), 도시 그림에도 있어야
    /// 후원자에게 보고하는 대목이 원본과 같아진다.
    /// </remarks>
    private readonly System.Windows.Shapes.Rectangle _shade = new()
    {
        Fill = new SolidColorBrush(Color.FromArgb(0x88, 0x18, 0x30, 0x70)),
        Visibility = Visibility.Collapsed,
        IsHitTestVisible = false,
    };

    /// <summary>그림을 파랗게 덮거나 걷는다. 함대 쪽지도 같이 감췄다 낸다.</summary>
    public void Shade(bool on)
    {
        _shade.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        _shipNote?.Shade(on);
        _hintNote?.Shade(on);
        _foundNote?.Shade(on);
        _skillNote?.Shade(on);
    }

    /// <summary>건물 이름표들. 명령 창이 열리면 다 감춘다.</summary>
    private readonly List<Border> _tags = [];

    /// <summary>이 판. 게임 폴더 · 표 · 소리를 여기서 얻는다.</summary>
    private readonly Engine.Game _game;

    /// <summary>배를 사면 여기서 돈이 빠진다. 판이 든 것을 그대로 쓴다.</summary>
    private readonly Player _player;

    /// <summary>건물에 들어갈 때 곡을 바꾼다. 없으면(시험용) 아무것도 안 한다.</summary>
    private readonly BgmPlayer? _bgm;

    /// <summary>건물 표. 가르치는 기능을 이름으로 풀 때 쓴다.</summary>
    private readonly CityBuildingTable _table;

    /// <summary>초상화(게임 자료). 설득할 때에야 연다.</summary>

    // 도서관 열람에 쓴다. 책 표를 못 읽었으면 열람 줄이 흐린 채로 남는다.
    private readonly BookTable? _library;
    private readonly string _gameDirectory;
    private readonly string _cityName;
    private readonly int _cityId;

    /// <summary>이 도시의 문화권("이슬람", "북유럽" …). 건물 사진을 고르는 데 쓴다.</summary>
    private string _culture;

    /// <summary>
    /// 이 마을 문화권 번호(0~10). 시설의 화자 얼굴이 여기 따라 갈린다 —
    /// 같은 조선소라도 리스본과 이스탄불에 딴 사람이 앉는다.
    /// </summary>
    /// <remarks>
    /// 도구 창에서 이 마을 문화권을 갈면 창을 열어 둔 채로 바뀐다
    /// (<see cref="CityCultureEdits"/>) — 그래서 <c>readonly</c> 가 아니다.
    /// </remarks>
    private int _cultureNo;

    /// <summary>그림 배율. 건물 사진도 같은 배율로 놓아야 자리가 맞는다.</summary>
    private readonly int _scale;

    /// <summary>
    /// 도시 그림만의 배율 — 모드 「도시 그림 크게」면 <see cref="_scale"/> 에 고른 배율(기본 1.5배)을 곱한 것이고, 아니면 같다.
    /// 그림 · 금테 · 건물 누르는 자리 · 이름표 자리 · 가운데 애니메이션이 이것을 탄다. 쪽지 · 명령 창 · 도시 안 창들은
    /// <see cref="_scale"/> 그대로라 커지지 않는다(그림만 키워 달라는 요청).
    /// </summary>
    private readonly double _pic;

    /// <summary>그림 배율 — 도시 안에서 뜨는 창(아이템·시장)이 같은 배로 커지려고 본다.</summary>
    public int Scale => _scale;

    /// <summary>틀(<see cref="CityFrame"/>)을 둘렀으면 그 두께(점), 못 읽었으면 0. 그림은 그만큼 안쪽에 있다.</summary>
    private readonly int _frameBorder;

    /// <summary>
    /// 이 도시에서 도는 곡. 문화권마다 다르다 — 시설에서 나오면 이 곡으로 돌아간다.
    /// </summary>
    private readonly int _cityTrack;

    /// <summary>출항을 골랐는지. 창을 그냥 닫으면 false.</summary>
    public bool Sailed { get; private set; }

    /// <summary>
    /// 도시 창이 이미 닫혔는지. 상자는 모달이 아니라(<see cref="GameWindow"/>) 대사가 떠 있는 동안에도 네비게이션으로 출항할 수
    /// 있고, 그러면 대사를 띄운 쪽이 닫힌 창에서 이어 돈다 — 그 뒤 일은 이것을 보고 그만둔다(버그 리포트 #160 · #161).
    /// </summary>
    internal bool Gone { get; private set; }

    /// <summary>
    /// 성문에서 <b>탐험을 떠난다</b> 를 골랐는지.
    /// </summary>
    /// <remarks>
    /// 마을이 닫히고 뭍으로 나선다 — 배는 항구에 대 둔 채 말을 타고 걷는다. 되돌아오는
    /// 것은 뭍 커맨드의 "승선" 이 맡는다(<see cref="Rendering.WorldMapHost.Embark"/>).
    /// </remarks>
    public bool Explored { get; private set; }

    /// <summary>
    /// 바다로 닿아 뜬 항구 차림표에서 곧장 출항했는지 — 그때는 나서는 열흘이 없다
    /// (<c>0x00477310</c> 이 건물 <c>+0x98</c>「닿아서 들어옴」이 0 일 때만 열흘을 보낸다).
    /// </summary>
    public bool SailedOnArrival { get; private set; }

    /// <summary>
    /// 지금 열려 있는 항구·성문 — 나설 때(마지막 줄·ESC) 부관이 한마디 한다. 딴 건물이면 null.
    /// </summary>
    private FacilityKind? _gateway;

    /// <summary>
    /// 그 항구·성문에 <b>밖에서 닿아</b> 들어왔는지(건물 <c>+0x98</c>, <c>0x004A258A</c>).
    /// 바다로 닿으면 항구 차림표가 먼저 뜨고 마지막 줄이 「마을에 들어간다」다(<c>0x0047797E</c>).
    /// </summary>
    private bool _arrived;

    /// <summary>펼치기 시작하는 크기(제 크기의 몇 곱).</summary>
    private const double OpenFrom = 0.1;

    /// <summary>다 펼쳐졌을 때의 자리와 크기.</summary>
    private double _openLeft, _openTop, _openWidth, _openHeight;

    /// <summary>
    /// 도시 그림이 가운데서 펼쳐지며 열린다.
    /// </summary>
    /// <remarks>
    /// 창(HWND)을 따로 쓰므로 창의 크기와 자리를 함께 움직인다 — 크기만 키우면 왼쪽 위가
    /// 붙박이라 한쪽으로 자라는 것처럼 보인다. 네 값을 같은 박자로 움직여야 가운데가 안 흔들린다.
    ///
    /// 끝나면 <b>애니메이션을 떼고</b> 값을 손으로 박는다. 안 떼면 그 값이 물려 있어
    /// 나중에 <see cref="GameUi.CarryOwnedWindows"/> 가 창을 옮기려 해도 먹히지 않는다.
    /// </remarks>
    private void PlayOpening(CityOpenEffect effect)
    {
        var span = TimeSpan.FromMilliseconds(effect switch
        {
            CityOpenEffect.Expand => 220,
            CityOpenEffect.Zoom => 320,     // 넘쳤다 돌아올 참이 있어야 해서 조금 길다
            _ => 250,
        });
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        DoubleAnimation To(double from, double to) =>
            new(from, to, span) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };

        // 끝나면 물려 있던 값을 떼고 손으로 박는다.
        void Settle()
        {
            foreach (var prop in new[] { WidthProperty, HeightProperty, LeftProperty, TopProperty, OpacityProperty })
                BeginAnimation(prop, null);
            Width = _openWidth;
            Height = _openHeight;
            Left = _openLeft;
            Top = _openTop;
            Opacity = 1;
        }

        DoubleAnimation lead;
        switch (effect)
        {
            case CityOpenEffect.Expand:
                double w0 = _openWidth * OpenFrom, h0 = _openHeight * OpenFrom;
                lead = To(w0, _openWidth);
                BeginAnimation(HeightProperty, To(h0, _openHeight));
                BeginAnimation(LeftProperty, To(_openLeft + (_openWidth - w0) / 2, _openLeft));
                BeginAnimation(TopProperty, To(_openTop + (_openHeight - h0) / 2, _openTop));
                lead.Completed += (_, _) => Settle();
                BeginAnimation(WidthProperty, lead);
                break;

            case CityOpenEffect.Slide:
                lead = To(SystemParameters.VirtualScreenWidth, _openLeft);
                lead.Completed += (_, _) => Settle();
                BeginAnimation(LeftProperty, lead);
                break;

            case CityOpenEffect.Fade:
                lead = To(0, 1);
                lead.Completed += (_, _) => Settle();
                BeginAnimation(OpacityProperty, lead);
                break;

            case CityOpenEffect.Zoom:
                ZoomIn(span);
                break;
        }
    }

    /// <summary>
    /// 파워포인트의 "확대/축소" 처럼 그림만 키운다 — 커지면서 흐림이 걷히고 끝에서 살짝 넘친다.
    /// </summary>
    /// <remarks>
    /// 창은 건드리지 않고 안의 그림에만 <see cref="ScaleTransform"/> 을 건다. 창의 크기·자리를
    /// 움직이지 않으므로 <see cref="GameUi.CarryOwnedWindows"/> 와도 부딪히지 않는다.
    /// 넘쳤다 돌아오는 맛은 <see cref="BackEase"/> 가 낸다.
    /// </remarks>
    /// <remarks>
    /// <b>깜빡이지 않게 하는 요령이 둘 있다.</b>
    ///
    /// 하나, 애니메이션을 <see cref="FillBehavior.HoldEnd"/> 로 둔다. <c>Stop</c> 으로 두면
    /// 끝나는 순간 값이 <i>처음 값</i>으로 되돌아간다 — 흐림처럼 짧게 끝나는 것을 <c>Stop</c>
    /// 으로 두면 중간에 그림이 한 번 사라졌다 돌아온다.
    ///
    /// 둘, 다 끝난 뒤 값을 먼저 박고 그 다음에 애니메이션을 뗀다. 차례가 바뀌면 떼는 순간
    /// 한 틱 동안 옛 값이 드러난다.
    ///
    /// 창 바탕도 건드리지 않는다. <c>AllowsTransparency</c> 가 켜진 창은 바탕을 갈면 통째로
    /// 다시 그려져 눈에 띈다 — 다 자란 그림이 창을 꽉 채우므로 비워 둔 채로 두어도 된다.
    /// </remarks>
    private void ZoomIn(TimeSpan span)
    {
        if (Content is not FrameworkElement box) return;

        var scale = new ScaleTransform(ZoomFrom, ZoomFrom);
        box.RenderTransformOrigin = new Point(0.5, 0.5);
        box.RenderTransform = scale;
        box.Opacity = 0;

        var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 };
        DoubleAnimation Grow() => new(ZoomFrom, 1, span) { EasingFunction = ease };

        var lead = Grow();
        lead.Completed += (_, _) =>
        {
            // 값부터 박고 나서 뗀다.
            box.Opacity = 1;
            box.BeginAnimation(OpacityProperty, null);
            box.RenderTransform = Transform.Identity;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        };

        scale.BeginAnimation(ScaleTransform.ScaleXProperty, lead);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, Grow());
        // 흐림은 먼저 걷힌다 — 끝까지 끌면 넘쳤다 돌아오는 동안 반투명해 보인다.
        box.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(span.TotalMilliseconds * 0.6)));
    }

    /// <summary>확대/축소가 시작하는 배율.</summary>
    private const double ZoomFrom = 0.3;

    private CityPicView(Engine.Game game, string cityName, BitmapSource picture, int scale, double picScale,
                          int cityId, Rect mapArea, int cityTrack, string culture)
    {
        // 판이 든 것을 그대로 든다 — 표를 여기서 따로 열지 않는다.
        _game = game;
        _player = game.Player;
        _bgm = game.Bgm;
        _table = game.Buildings!;      // 부르는 쪽에서 없으면 창을 아예 안 연다
        _library = game.Books;
        _gameDirectory = game.Directory;

        _culture = culture;
        // 문화권 번호는 열 때 한 번만 묻는다 — 시설들이 제 화자 얼굴을 찾는 데 쓴다.
        _cultureNo = game.CityRows?.CultureOf(cityId) ?? 0;
        _scale = scale;
        _pic = picScale;
        _cityTrack = cityTrack;
        _cityName = cityName;
        _cityId = cityId;

        // 도구 창에서 문화권을 갈면 그 자리에서 따라간다 — 창을 닫았다 열 것 없이
        // 조선소 얼굴이 바뀌는지 보려는 것이 그 기능의 뜻이다.
        CityCultureEdits.Changed += OnCultureChanged;
        Closed += (_, _) => CityCultureEdits.Changed -= OnCultureChanged;

        Title = cityName;                 // 화면에는 안 나온다 — 창 목록에서만 쓴다
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Background = Brushes.Black;       // 그림에 가려 안 보인다

        // 부수기 전에 주인 창(함대 창)을 띄워 둔다 — 안 그러면 초점이 다른 앱으로
        // 샜다가 돌아온다. 도시 창은 테도 없고 작업표시줄에도 없어서 윈도가 다음에
        // 띄울 창을 못 고르기 때문이다.
        Closing += (_, _) => Owner?.Activate();

        // 창 크기는 <b>틀을 두른 그림</b> 크기다(416x336 — 원본도 CITYFRM.CDS 로 여덟 점 틀을 두른다, 0x004924DB).
        // 틀을 못 읽으면 그림 크기 그대로다. 제목 줄이 없어(WindowStyle.None) 테가 붙지 않는다.
        var frame = CityFrame.TryGetBgra(game.Directory, CityFrame.GoldPart);
        _frameBorder = frame != null ? CityFrame.Border : 0;
        double fullW = (CityPictures.Width + _frameBorder * 2) * _pic,
               fullH = (CityPictures.Height + _frameBorder * 2) * _pic;

        // 지도를 덮는 남색 막은 이 창이 아니라 지도(D3D) 쪽에서 씌운다 — 그래야 이 그림을
        // 끌어 옮겨도 막이 따라오지 않는다. 원본도 막과 그림이 따로다.
        // 처음 자리는 원본처럼 지도 한가운데다(옮기는 것은 손으로).
        if (mapArea.Width > 0 && mapArea.Height > 0)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            // 다 펼쳐졌을 때의 자리. 펼치는 동안에는 이 한가운데를 축으로 커진다.
            _openLeft = mapArea.X + (mapArea.Width - fullW) / 2;
            _openTop = mapArea.Y + (mapArea.Height - fullH) / 2;
            _openWidth = fullW;
            _openHeight = fullH;

            // 효과는 개발 창에서 고른다. 크기를 움직이려면 SizeToContent 를 꺼야 한다.
            SizeToContent = SizeToContent.Manual;
            Width = fullW;
            Height = fullH;
            Left = _openLeft;
            Top = _openTop;

            var effect = GameSettings.CityOpenEffect;
            if (effect == CityOpenEffect.Expand)
            {
                Width = fullW * OpenFrom;
                Height = fullH * OpenFrom;
                Left = _openLeft + (fullW - Width) / 2;
                Top = _openTop + (fullH - Height) / 2;
            }
            else if (effect == CityOpenEffect.Slide)
            {
                Left = SystemParameters.VirtualScreenWidth;      // 화면 오른쪽 바깥
            }
            else if (effect == CityOpenEffect.Fade)
            {
                AllowsTransparency = true;   // 이것을 켜야 Opacity 가 창에 먹는다
                Opacity = 0;
            }
            else if (effect == CityOpenEffect.Zoom)
            {
                // 창은 제 크기 그대로 두고 그림만 키운다. 창 바탕이 검으면 다 자라기 전에
                // 검은 네모가 먼저 보이므로, 바탕을 비우고 그림만 뜨게 한다.
                AllowsTransparency = true;
                Background = Brushes.Transparent;
            }

            if (effect != CityOpenEffect.None) Loaded += (_, _) => PlayOpening(effect);
        }
        else
        {
            // 지도 자리를 모르면 owner 한가운데에 제 크기로 띄운다(펼치지 않는다).
            //
            // 크기를 <b>손으로 박는다</b>. 예전에는 SizeToContent 에 맡겼는데, 이 창의 속은
            // Viewbox(Stretch.Fill) 라 창에 맞춰 늘어난다 — 크기를 속에서 재고 속을 다시
            // 창에 맞추는 두 규칙이 서로를 밀어, 창이 화면만 하게 부풀어 오르는 일이 있었다
            // (도시 그림이 전체 화면으로 뜨던 것이 이것이다).
            SizeToContent = SizeToContent.Manual;
            Width = fullW;
            Height = fullH;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            // 펼침 효과는 안 쓰지만, 뒤에 무엇이 이 값을 보더라도 창 크기와 어긋나지 않게 둔다.
            _openWidth = fullW;
            _openHeight = fullH;
        }

        var image = new Image
        {
            Source = picture,
            Width = CityPictures.Width * _pic,
            Height = CityPictures.Height * _pic,
            Stretch = Stretch.Fill,
        };
        // 도트 그림이라 늘릴 때 섞으면 뭉개진다 — 게임 화면처럼 각을 살린다.
        RenderOptions.SetBitmapScalingMode(image, GameUi.SpriteScaling);
        // 모드 「도시 그림 업스케일링」 — 키워 둔 그림이 있으면 그것으로, 없으면 먼저 만들게 하고 다 되면 갈아 끼운다.
        Upscaled(image, picture, CityPictures.Width, CityPictures.Height);

        // 그림 위에 따로 올리는 건물 — 도시 그림에 섞어 칠하지 않고 한 겹 위에 얹는다.
        // 지금은 시나리오가 본거지로 삼은 도시의 자택 하나다(원본 그림에는 리스본 · 세비야에만 자택이 그려져 있다).
        var raised = new Canvas { Width = image.Width, Height = image.Height, IsHitTestVisible = false };
        if (game.Player.HomePort == cityId && game.Buildings?.ExtraHome(cityId) is { } home
            && game.CityPics is { } pictures && BuildingSprites.Home(pictures, game.Buildings) is { } art)
        {
            var sprite = BitmapSource.Create(BuildingSprites.BoxW, BuildingSprites.BoxH, 96, 96,
                                             PixelFormats.Bgra32, null, art, BuildingSprites.BoxW * 4);
            sprite.Freeze();
            var house = new Image
            {
                Source = sprite,
                Width = BuildingSprites.BoxW * _pic,
                Height = BuildingSprites.BoxH * _pic,
                Stretch = Stretch.Fill,
            };
            RenderOptions.SetBitmapScalingMode(house, GameUi.SpriteScaling);
            Upscaled(house, sprite, BuildingSprites.BoxW, BuildingSprites.BoxH);
            Canvas.SetLeft(house, home.X * _pic);
            Canvas.SetTop(house, home.Y * _pic);
            raised.Children.Add(house);
        }

        // 더한 도시(나소 따위)의 건물 — 배경 그림에는 건물이 없고, 원본 도시 그림에서 오려 낸 건물을 자택처럼 한 겹 위에 얹는다(AddedCities).
        foreach (var b in game.Buildings?.InCity(cityId) ?? [])
        {
            if (Local.Helpers.AddedCities.BuildingArt(cityId, b.Code) is not { } px) continue;
            var sprite = BitmapSource.Create(BuildingSprites.BoxW, BuildingSprites.BoxH, 96, 96,
                                             PixelFormats.Bgra32, null, px, BuildingSprites.BoxW * 4);
            sprite.Freeze();
            var piece = new Image
            {
                Source = sprite,
                Width = BuildingSprites.BoxW * _pic,
                Height = BuildingSprites.BoxH * _pic,
                Stretch = Stretch.Fill,
            };
            RenderOptions.SetBitmapScalingMode(piece, GameUi.SpriteScaling);
            Upscaled(piece, sprite, BuildingSprites.BoxW, BuildingSprites.BoxH);
            Canvas.SetLeft(piece, b.X * _pic);
            Canvas.SetTop(piece, b.Y * _pic);
            raised.Children.Add(piece);
        }

        var picBox = new Grid
        {
            Width = image.Width,
            Height = image.Height,
            ClipToBounds = true,
            Children = { image, raised, _layer },
        };

        // 틀 위에 그림을 여덟 점 안쪽으로 얹는다. 건물 자리 셈은 그림(picBox) 기준이라 그대로다.
        var frameBox = _frameBox = new Grid { Width = fullW, Height = fullH };
        if (frame != null)
        {
            var frameImage = new Image
            {
                Source = BitmapSource.Create(CityFrame.Width, CityFrame.Height, 96, 96,
                                             PixelFormats.Bgra32, null, frame, CityFrame.Width * 4),
                Width = fullW,
                Height = fullH,
                Stretch = Stretch.Fill,
            };
            RenderOptions.SetBitmapScalingMode(frameImage, GameUi.SpriteScaling);
            frameBox.Children.Add(frameImage);
        }
        picBox.HorizontalAlignment = HorizontalAlignment.Left;
        picBox.VerticalAlignment = VerticalAlignment.Top;
        picBox.Margin = new Thickness(_frameBorder * _pic);
        frameBox.Children.Add(picBox);

        // 사건이 도는 동안 그림을 파랗게 덮는 막. 지도 쪽의 WorldMapHost.Shaded 와 같은 몫이다.
        // <b>금테까지</b> 덮는다 — 그림 칸에만 깔았더니 나중에 두른 테만 밝게 남았다.
        _shade.Width = fullW;
        _shade.Height = fullH;
        frameBox.Children.Add(_shade);

        // 함대 쪽지는 이 창이 자리를 잡은 뒤에야 옆에 붙일 수 있다.
        Loaded += (_, _) =>
        {
            _shipNote = FleetLabelWindow.Attach(this, 13 * scale);
            _hintNote = FleetLabelWindow.Attach(this, 13 * scale, belowFleet: true);
            _foundNote = FleetLabelWindow.Attach(this, 13 * scale, FleetLabelWindow.Slot.Found);
            _noteFontSize = 13 * scale;
            RefreshShipLabel();
            SyncSkillNote();
        };
        GameSettings.ShowFleetOverlayChanged += RefreshShipLabel;
        GameSettings.ShowHintOverlayChanged += RefreshShipLabel;
        GameSettings.ShowDiscoveryCountChanged += RefreshShipLabel;
        GameSettings.ShowBookMarkChanged += SyncBookMark;
        // 개발 창에서 켜고 끄면 떠 있는 도시 창에도 곧바로 든다.
        GameSettings.ShowSkillOverlayChanged += SyncSkillNote;
        GameSettings.ShowContractHintOverlayChanged += SyncSkillNote;
        // 도시 창이 닫히면 쪽지도 같이 접는다(주인 창이 닫히면 따라 닫히지만, 펼침 효과로
        // 미끄러지는 동안 닫는 자리도 있어 손으로 짚어 둔다).
        Closed += (_, _) =>
        {
            Gone = true;
            GameSettings.ShowSkillOverlayChanged -= SyncSkillNote;
            GameSettings.ShowContractHintOverlayChanged -= SyncSkillNote;
            GameSettings.ShowFleetOverlayChanged -= RefreshShipLabel;
            GameSettings.ShowHintOverlayChanged -= RefreshShipLabel;
            GameSettings.ShowDiscoveryCountChanged -= RefreshShipLabel;
            GameSettings.ShowBookMarkChanged -= SyncBookMark;
            _foundNote?.Close(); _foundNote = null;
            _shipNote?.Close(); _shipNote = null;
            _hintNote?.Close(); _hintNote = null;
            _skillNote?.Close(); _skillNote = null;
        };

        // 조선소에서 배를 사거나 이름을 바꾸고 돌아오면 이 창이 다시 활성화된다 — 그때 고쳐 쓴다.
        // 술집에서 부하를 들이고 돌아와도 같다 — 기능·언어 쪽지도 새로 채운다.
        Activated += (_, _) =>
        {
            RefreshShipLabel();
            SyncBookMark();     // 도서관에서 책을 읽고 나오거나 말 잘하는 부하를 들이면 바뀐다
            _skillNote?.Refresh(_game);
        };

        // 도시 그림에 그려진 마을 사람들. <b>건물보다 먼저</b> 깐다 — 자리가 겹치면 건물이 이긴다(0x00491DC0).
        foreach (var folk in _game.TownFolk?.InCity(cityId) ?? []) AddFolk(folk, _pic);

        // 게임 건물 표에 적힌 그대로 얹는다 — 그 도시에 있는 건물만, 원본이 쓰는 자리에.
        // 코드가 <b>큰</b> 것부터 깔아 낮은 것이 위에 오게 한다 — 겹치면 낮은 코드가 이긴다(0x00491D58).
        bool harborPlaced = false;
        foreach (var building in Enumerable.Reverse(Standing(cityId)))
        {
            AddSpot(building, _pic);
            if (building.Kind == "항구") harborPlaced = true;
        }

        SyncBookMark();

        // 표에 항구가 없는데 함대가 여기 닻을 내렸으면 아무 데나 눌러도 항구 명령 창이 열린다(건물 판이
        // 먼저 먹는다) — 배를 두고 갇히지 않게 둔 우리 쪽 비상구다. 원본은 항구 줄이 없으면 시설을 아예
        // 안 연다(0x004A2566) — <b>뭍 한가운데 마을</b>(항구 없는 90곳)에서 빈 자리를 눌러 항구가 뜨던 것은
        // 원본에 없는 길이라 막는다. 그 마을은 성문으로 나선다.
        _harborPlaced = harborPlaced;
        bool bareHarbor = !harborPlaced && _player.FleetHere(cityId, 1);
        if (bareHarbor)
        {
            picBox.Cursor = Cursors.Hand;
            picBox.MouseLeftButtonUp += (_, _) =>
            {
                if (MenuOpen) return;   // 창이 떠 있으면 그림을 눌러도 안 열린다
                OpenBareHarbor(arrived: false);
            };
        }

        // 게임 화면에는 제목 줄도 안내 줄도 없다. 그림 한 장이 곧 창이다.
        // 펼치는 동안 창이 작아지므로 그림도 같이 줄어야 한다 — Viewbox 가 창에 맞춰 준다.
        // 다 펼쳐지면 창과 그림이 같은 크기라 배율이 1 이 되어, 건물 누르는 자리도 그대로 맞는다.
        Content = new Viewbox { Child = frameBox, Stretch = Stretch.Fill };

        // 제목 줄이 없어도 옮길 수는 있어야 한다 — 그림의 아무 데나 잡으면 끌린다.
        // 건물 판과 명령 창은 누르는 자리라 제 몫으로 삼키므로 여기까지 오지 않는다.
        // 항구를 못 찾은 그림은 그림 전체가 누르는 자리라 끌기를 달지 않는다.
        if (!bareHarbor)
            picBox.MouseLeftButtonDown += (_, _) =>
            {
                if (Mouse.LeftButton == MouseButtonState.Pressed) DragMove();
            };
        // 틀을 잡아도 끌린다 — 틀은 누르는 자리가 아니라 늘 끌기다.
        frameBox.MouseLeftButtonDown += (_, _) =>
        {
            if (Mouse.LeftButton == MouseButtonState.Pressed) DragMove();
        };

        // 그림을 옮기면 옆에 붙은 커맨드 창도 같이 옮긴다. 함대 창이 옮겨져 이 그림이
        // 끌려갈 때에도 같은 길로 이어진다.
        GameUi.CarryOwnedWindows(this);

        // 오른쪽 단추는 원본처럼 도시 커맨드 창을 연다.
        //
        // ESC 는 <b>열려 있는 창만</b> 닫는다. 예전에는 그림 창까지 닫아 버려서 아무것도
        // 안 열린 채로 ESC 를 누르면 그대로 바다로 나갔다 — 원본에는 그런 길이 없다.
        // 도시를 나가는 길은 항구의 "출항" 하나뿐이다(HarborMenu.ConfirmSail).
        KeyDown += (_, e) =>
        {
            if (e.Key is not Key.Escape)
            {
                // 차림표는 따로 뜬 창이라, 대사 창을 닫거나 사진 속 사람을 누른 뒤처럼 초점이 이 그림 창에 와 있으면
                // 방향키 · Enter 가 차림표에 안 갔다 — 왕궁에서 「설득」에서 「왕궁을 나온다」로 못 내려갔다(제보).
                // 차림표가 떠 있으면 글쇠를 그 창에 넘긴다.
                if ((Menus.FacilityWindow ?? _cityMenu.Window) is { IsVisible: true } menu && menu != this)
                {
                    e.Handled = ForwardKey(menu, e);
                    return;
                }
                e.Handled = PickByKey(e.Key);
                return;
            }
            e.Handled = true;
            // 창이 초점을 쥐고 있으면 그쪽이 제 ESC 로 닫힌다(MenuWindow). 여기까지 온 것은
            // 그림이 초점을 쥔 자리라, 열려 있는 것이 있으면 대신 닫아 준다.
            Menus.CloseOpen();
        };
        MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            ShowCityMenu(cityName, ToScreen(e.GetPosition(this)));
        };
        Closed += (_, _) => CloseCityMenu();   // 그림 창을 닫으면 커맨드 창도 같이 닫는다
        Closed += (_, _) => Engine.Town.KeeperTongue.Here = null;   // 도시를 나서면 주인 말 셈도 걷는다
    }

    /// <summary>
    /// 건물 하나를 누를 수 있게 한다. 커서를 올리면 이름표가 밑에 뜨고, 누르면 명령 창이 열린다.
    /// </summary>
    private void AddSpot(CityBuildingTable.Building building, double scale)
    {
        var facility = Facility.For(building.Kind, building.Code);
        var tag = GameUi.NameTag(building.Kind);   // 지도 이름표에는 종류가 뜬다("술집")
        _layer.Children.Add(tag);
        _tags.Add(tag);

        // 누를 자리는 상자(96x80)의 가운데 절반이다 — 48x40(0x004733E0).
        var a = new Rect(building.HitX, building.HitY, building.HitWidth, building.HitHeight);
        var spot = new Border
        {
            Width = a.Width * scale,
            Height = a.Height * scale,
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
        };
        Canvas.SetLeft(spot, a.X * scale);
        Canvas.SetTop(spot, a.Y * scale);
        _spots.Add((building, tag, a, scale));
        spot.MouseEnter += (_, _) =>
        {
            // 명령 창이 떠 있으면 커서를 올려도 아무 반응이 없다 — 원본은 창이 도는 동안 도시 화면이 사건을
            // 받지 않는다(0x00487820 이 고를 때까지 안 돌아온다). 반응하면 누를 수 있을 것처럼 보인다.
            if (Unreachable(spot)) return;
            ShowTag(tag, a, scale);
            _pickedCode = building.Code;   // 커서를 올리면 글쇠 고름도 그리로 간다(0x00491C7B)
        };
        spot.MouseLeave += (_, _) => tag.Visibility = Visibility.Collapsed;
        // 건물을 누른 것은 여기서 삼킨다 — 안 그러면 그림 끌기가 먼저 걸려 메뉴가 안 열린다.
        spot.MouseLeftButtonDown += (_, e) => e.Handled = true;
        spot.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (MenuOpen) return;   // 명령 창이 떠 있으면 딴 건물은 안 눌린다
            Enter(building);
        };
        // 오른쪽 단추로 건물을 누르면 곧장 들지 않고 묻는다(0x004918D6 이 자리에 0x100 을 얹고,
        // 0x004934E0 이 그 건물 이름을 제목으로 「안으로 들어간다 · 도시로 돌아간다」를 낸다).
        // 빈 자리를 오른쪽으로 누르면 도시 커맨드다(0x110) — 그것은 창이 받는다.
        spot.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (MenuOpen) return;
            AskEnter(building);
        };
        _layer.Children.Add(spot);
    }

    /// <summary>
    /// 곧장 들지 않고 묻는다 — 오른쪽 단추와 글쇠(Enter · Space)가 이 길이다(<c>0x004934E0</c>).
    /// </summary>
    private void AskEnter(CityBuildingTable.Building building)
    {
        string title = building.Name.Length > 0 ? building.Name : building.Kind;
        // 「도시로 돌아간다」는 나가기 줄이라 「취소」와 같은 회녹색 띠로 낸다.
        if (ChoiceDialog.Ask(this, title, ["안으로 들어간다"], "도시로 돌아간다") == 0) Enter(building);
    }

    /// <summary>도서관 왼쪽 위의 「읽을 책」 표시 — 빨간 점이다(책등 그림은 쓰지 말자고 했다). 도서관이 없으면 null.</summary>
    private System.Windows.Shapes.Ellipse? _bookMark;

    /// <summary>점의 지름(도시 그림 점).</summary>
    private const double BookMarkSize = 7;

    /// <summary>누를 자리의 왼쪽 위에서 건물 지붕까지 들여놓는 만큼(도시 그림 점).</summary>
    private const double BookMarkInsetX = 9, BookMarkInsetY = 5;

    /// <summary>도서관의 건물 코드.</summary>
    private const int LibraryCode = 8;

    /// <summary>도서관에 지금 읽을 책(서가의 파란 책)이 있으면 표시를 내고, 없으면 걷는다(요청).</summary>
    private void SyncBookMark()
    {
        if (_spots.FirstOrDefault(s => s.Building.Code == LibraryCode) is not { Building.Kind.Length: > 0 } library) return;
        bool show = GameSettings.ShowBookMark && Books.Unread().Count > 0;
        if (show && _bookMark == null)
        {
            double size = BookMarkSize * library.Scale;
            _bookMark = new System.Windows.Shapes.Ellipse
            {
                Width = size, Height = size, IsHitTestVisible = false,
                Fill = new SolidColorBrush(Color.FromRgb(0xD0, 0x20, 0x18)),
                Stroke = new SolidColorBrush(Color.FromRgb(0x38, 0x08, 0x08)), StrokeThickness = library.Scale * 0.75,
            };
            // 건물 지붕의 왼쪽 위에 붙인다. 그림 끝에 선 건물이면 그림 안으로 들인다.
            Canvas.SetLeft(_bookMark, Math.Max(0, (library.Area.X + BookMarkInsetX) * library.Scale));
            Canvas.SetTop(_bookMark, Math.Max(0, (library.Area.Y + BookMarkInsetY) * library.Scale));
            _layer.Children.Add(_bookMark);
        }
        if (_bookMark != null) _bookMark.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>화면 밖 시험(<c>CDS_DIALOG=bookmark:&lt;도시&gt;</c>) — 읽을 책과 표시, 한 권씩 읽었을 때 걷히는지 낸다.</summary>
    internal string BookMarkForTest(bool readAll)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var unread = Books.Unread();
        double ms = watch.Elapsed.TotalMilliseconds;
        if (readAll && _game.Books is { } books)
            foreach (var book in books.InLibrary(_cityId, _player.Date.Year).Where(b => unread.Contains(b.Title)))
                foreach (int hint in book.Hints) _player.GainHint(hint);
        SyncBookMark();
        return $"{_cityName} 읽을 책 {unread.Count} [{string.Join(", ", unread)}] {ms:0.0}ms · 표시 {_bookMark?.Visibility.ToString() ?? "없음"}";
    }

    /// <summary>그림에 올린 건물들 — 글쇠로 고를 때 차례와 이름표 자리를 여기서 찾는다.</summary>
    private readonly List<(CityBuildingTable.Building Building, Border Tag, Rect Area, double Scale)> _spots = [];

    /// <summary>글쇠로 고른 건물 코드(<c>[+0x1E0]</c>). 닿은 건물(항구·성문)이나 마지막에 든 건물에서 시작한다.</summary>
    private int _pickedCode = -1;

    /// <summary>
    /// 방향 글쇠로 건물을 고른다(<c>0x00491981</c>) — ↑·← 는 앞, →·↓ 는 뒤 코드로 돌며 선 건물만 밟고,
    /// 고른 건물에 이름표를 띄운다(<c>0x0044C150</c>). Enter · Space 는 그 건물을 묻는다(<c>0x0049195D</c>).
    /// </summary>
    private bool PickByKey(Key key)
    {
        if (_spots.Count == 0 || MenuOpen) return false;
        var order = _spots.OrderBy(sp => sp.Building.Code).ToList();
        int at = order.FindIndex(sp => sp.Building.Code == _pickedCode);

        switch (GameUi.Arrow(key))
        {
            case Key.Up or Key.Left:
                at = at < 0 ? order.Count - 1 : (at - 1 + order.Count) % order.Count;
                break;
            case Key.Right or Key.Down:
                at = at < 0 ? 0 : (at + 1) % order.Count;
                break;
            case Key.Enter or Key.Space:
                if (at < 0) return false;
                AskEnter(order[at].Building);
                return true;
            // 「0」 글쇠는 오른쪽 클릭과 같다 — 도시 커맨드 창을 그림 왼쪽 위에 낸다(0x00491CCA → 0x00491D01).
            case Key.D0 or Key.NumPad0:
                ShowCityMenu(_cityName, ToScreen(new Point(0, 0)));
                return true;
            default:
                return false;
        }

        _pickedCode = order[at].Building.Code;
        foreach (var tag in _tags) tag.Visibility = Visibility.Collapsed;
        ShowTag(order[at].Tag, order[at].Area, order[at].Scale);
        return true;
    }

    /// <summary>
    /// 그림에 서 있는 마을 사람 하나를 누를 수 있게 한다(<c>0x00491DC0</c>).
    /// </summary>
    /// <remarks>
    /// 사람 그림은 도시 그림에 이미 있고 표는 누를 자리만 준다. 건물 자리와 겹치면 건물이 먼저다 —
    /// 건물 자리를 뒤에 얹지 않고 여기서 먼저 깔아 두는 것으로 갈음한다.
    /// </remarks>
    private void AddFolk(TownFolkTable.Folk folk, double scale)
    {
        var a = new Rect(folk.HitX, folk.HitY, folk.HitWidth, folk.HitHeight);

        // 커서를 올리면 「남」·「여」 이름표가 뜬다(0x00491BB4 — 갈래 200 위가 여자다).
        var tag = GameUi.NameTag(folk.Kind >= TownFolkTable.FemaleKind ? "여" : "남");
        _layer.Children.Add(tag);
        _tags.Add(tag);
        var spot = new Border
        {
            Width = a.Width * scale,
            Height = a.Height * scale,
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
        };
        Canvas.SetLeft(spot, a.X * scale);
        Canvas.SetTop(spot, a.Y * scale);
        spot.MouseEnter += (_, _) =>
        {
            if (Unreachable(spot)) return;   // 명령 창이 떠 있으면 반응하지 않는다(건물과 같다)
            ShowTag(tag, a, scale);
        };
        spot.MouseLeave += (_, _) => tag.Visibility = Visibility.Collapsed;
        spot.MouseLeftButtonDown += (_, e) => e.Handled = true;
        spot.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (MenuOpen) return;
            TalkToFolk(folk);
        };
        _layer.Children.Add(spot);
    }

    /// <summary>
    /// 마을 사람이 한 마디 한다(<c>0x00492DC4</c>) — <b>얼굴도 이름도 없는</b> 창이다.
    /// </summary>
    /// <remarks>
    /// 1493년부터는 둘째 말이 있으면 그것을 한다. 갈래 100~102 는 반쯤 「이곳은 %s입니다.」·
    /// 「이곳은 %s의 도시입니다.」로 도시·나라 이름만 말한다(<c>0x00492E40</c>).
    /// 그 고장 말을 모르면 글자가 뭉개진다(<see cref="StrangerTalk.Garble"/>) — 부하가 더 잘하면
    /// 「[…]라고 말하고 있는 것 같습니다.」로 옮겨 준다.
    /// </remarks>
    /// <summary>멕시코의 도시 번호 — 마을 사람 말이 따로 박혀 있다(<c>0x00492E5B</c> 의 <c>cmp eax, 0xC9</c>).</summary>
    private const int MexicoCity = 201;

    private void TalkToFolk(TownFolkTable.Folk folk)
    {
        string words = folk.WordsOn(_player.Date.Year);
        // 멕시코(201)는 표 말을 안 쓰고 붙박이 넉 줄이다(0x00492E5B) — 갈래 100 은 반기는 말,
        // 나머지는 황금 이야기 가운데 rand(2) 로 하나.
        if (_cityId == MexicoCity)
            words = folk.Kind == 100
                ? _random.Next(2) == 0 ? "황금도시 멕시코에 잘 오셨습니다." : "이곳은 멕시코란 도시에요."
                : _random.Next(2) == 0 ? "이 도시에는 황금이 많이 있어요." : "이 도시는 멕시코라는 이름이에요.";
        else if (folk.Kind < 200 && _random.Next(2) != 0)
        {
            string nation = _game.Nations?.Find(_game.CityRows?.NationOf(_cityId) ?? -1)?.Name ?? "";
            words = _random.Next(2) == 0 || nation.Length == 0
                ? $"이곳은 {_cityName}입니다."
                : $"이곳은 {nation}의 도시입니다.";
        }

        // 말은 그 도시 나라 말이다 — 제독 수준으로 뭉개 들린다(0x004780E0).
        int language = _game.Nations?.Find(_game.CityRows?.NationOf(_cityId) ?? -1)?.Language ?? -1;
        int mine = language >= 0 && language < Skill.Languages.Length
            ? _player.SpeaksOf(Skill.Languages[language]) : Skill.MaxLevel;

        // 부하 가운데 그 말을 더 잘 아는 사람이 있으면 그 사람이 옮겨 준다(0x00492F47 → 0x0047CD20) —
        // 그 사람 수준으로 뭉갠 글을 그 얼굴로 「[%s]라고 말하고 있는 것 같습니다.」(0x0053BDE8) 한다.
        if (language >= 0 && BestTongue(language) is var (slot, level) && level > mine)
        {
            var who = _game.MateInfoAt(slot);
            var face = who is { } m ? _game.MateFace(m) : null;
            TalkDialog.Say(this, face, "",
                           $"[{StrangerTalk.Garble(words, level, _random)}]라고 말하고 있는 것 같습니다.");
            return;
        }

        NoticeDialog.Show(this, StrangerTalk.Garble(words, mine, _random));
    }

    /// <summary>
    /// 시설 주인의 말을 얼마나 알아듣는지(<c>0x00478050</c> · <c>0x00468F70</c>). 주인은 그 도시 소유국의 말과 그 건물이
    /// 가르치는 말(건물 표 <c>+0x30</c> 비트 13+i)을 한다(<c>0x00477EE0</c>). 제독은 그 가운데 가장 잘하는 말의 수준이고,
    /// 부관(자리 0) · 통역(자리 3)이 같은 셈으로 제독보다 높으면 그 사람이 옮겨 준다.
    /// </summary>
    private Engine.Town.KeeperTongue.Listener KeeperListener(uint teach)
    {
        // 다스리는 나라의 말과 처음 나라의 말(남의 땅이 되어도 고장 사람은 제 말을 쓴다).
        var spoken = _game.CityLanguages(_cityId);
        for (int i = 0; i < Skill.Languages.Length; i++)
            if ((teach >> (CityBuildingTable.SkillCount + i) & 1) != 0 && !spoken.Contains(i)) spoken.Add(i);
        // 말을 모르는 나라(원주민 마을 따위)면 다 알아듣는 것으로 둔다.
        if (spoken.Count == 0) return new(Skill.MaxLevel, null, 0);

        int mine = spoken.Max(i => _player.SpeaksOf(Skill.Languages[i]));
        uint[]? relayer = null;
        int best = mine;
        if (_game.World != null)
            foreach (int slot in Engine.Town.KeeperTongue.RelaySlots)   // 부관 · 통역(모드면 아무 자리나)
            {
                if (_game.MateRow(slot) is not { } row) continue;   // 인물 번호로
                int level = spoken.Max(i => i < row.Languages.Length ? row.Languages[i] : 0);
                if (level <= best || _game.MateInfoAt(slot) is not { } who) continue;
                best = level;
                relayer = _game.MateFace(who);
            }
        return new(mine, relayer, best);
    }

    /// <summary>그 말을 가장 잘 아는 부하와 그 수준(<c>0x0047CD20</c>). 아무도 없으면 빈 이름에 0 이다.</summary>
    private (int Slot, int Level) BestTongue(int language)
    {
        int best = -1;
        int level = 0;
        if (_game.World == null) return (best, level);

        for (int slot = 0; slot < Player.MaxMates; slot++)
        {
            if (_game.MateRow(slot) is not { } row) continue;   // 인물 번호로
            if (language >= row.Languages.Length || row.Languages[language] <= level) continue;
            best = slot;
            level = row.Languages[language];
        }
        return (best, level);
    }

    /// <summary>
    /// 건물이나 도시 명령 창이 떠 있는지. 원본은 창이 열린 채로는 <b>다른 건물을 못 누른다</b> —
    /// 먼저 창을 닫아야 한다. 예전에는 눌러지는 대로 그 건물 창으로 갈아탔다.
    /// </summary>
    private bool MenuOpen => _entering || Menus.FacilityWindow != null || _cityMenu.IsOpen;

    /// <summary>
    /// 명령 창이 떠 있어 그 자리를 못 누르는지 — 그러면 손 모양 커서도 거둔다. 창이 닫히면 다시 손이다.
    /// </summary>
    private bool Unreachable(FrameworkElement spot)
    {
        bool shut = MenuOpen;
        spot.Cursor = shut ? null : Cursors.Hand;
        return shut;
    }

    /// <summary>
    /// 건물 하나에 들어간다. 그림에서 눌러도, 커맨드의 "맵 포인트에 들어간다" 로 골라도
    /// 이 길을 지난다.
    /// </summary>
    private void Enter(CityBuildingTable.Building building, bool arrived = false)
    {
        // 발견 대본 · 이야기가 대사 창을 띄우고 도는 동안 쌓인 클릭 · 글쇠로 또 들지 않는다 — 느린 PC 에서 바자를
        // 여러 번 누르면 융단 대본이 겹쳐 돌아 금화 500닢이 누른 만큼 나갔다(버그 리포트 #120).
        if (_entering) return;
        _entering = true;
        try { EnterCore(building, arrived); }
        finally { _entering = false; }
    }

    /// <summary><see cref="Enter"/> 가 돌고 있는지 — 그동안 다른 건물 · 같은 건물에 또 들지 않는다.</summary>
    private bool _entering;

    private void EnterCore(CityBuildingTable.Building building, bool arrived)
    {
        // 건물이 곧 발견물이면 <b>그것이 맨 먼저</b>다 — 원본은 시설을 열기(0x00490AD0) 전에 도시 화면
        // 쪽에서 발견 대본을 돌리고(0x00492A5E~0x00492AF9), 결과가 밑값 2 로 남으면 건물에 안 든다.
        // 시나리오 이야기는 발견 이벤트보다도 먼저 본다(원본에 없는 길) — 로마의 산·피에트로 대성당처럼 발견 이벤트가
        // 명성으로 문을 막는 건물에서는, 원본 차례대로라면 막힌 채 끝나 장면이 영영 안 돈다.
        bool storyDone = Engine.Scenarios.IsBook(_player.ActiveStoryBook);
        if (storyDone)
        {
            _game.RulerFace = building.Code == PalaceCode ? () => RulerFaceOf(building.Code, building.Kind) : null;
            if (CheckStory(building.Code)) return;
        }

        if (!Discover(building)) return;

        // 왕궁이면 그 자리 국왕 얼굴을 걸어 둔다 — 대본의 화자 「국왕」(모드 「작위」)이 쓴다.
        _game.RulerFace = building.Code == PalaceCode ? () => RulerFaceOf(building.Code, building.Kind) : null;

        // 초심자 개인 이야기(이야기0/1)가 <b>맨 먼저</b>다 — 원본은 들어서자마자 0x004AB5A0 으로
        // 건물 사건을 보고, 장면이 돌았으면 보복·문간 관문·차림표를 다 건너뛰고 건물을 나선다
        // (0x004A266A → 0x004A26BC). 그래서 명성이 모자라도 이야기의 저택에는 불려 들어간다.
        // 시나리오 책은 위에서 이미 돌렸다 — 또 돌리면 건물을 안 막는 장면(「벌써 돌아왔는가？」)이 두 번 나왔다.
        if (!storyDone && CheckStory(building.Code)) return;

        // 배신한 후원자의 나라에서는 건물에 들어서다 보복을 당한다(0x004A267D → 0x00450140).
        if (Ambushed()) return;

        var facility = Facility.For(building.Kind, building.Code);
        // 이 건물 주인의 말을 얼마나 알아듣는지 걸어 둔다 — 대사 창이 주인 말을 그만큼 뭉갠다(KeeperTongue).
        var teach = building.TeachMask;
        Engine.Town.KeeperTongue.Here = () => KeeperListener(teach);
        if (_patronMenu != null) _patronMenu.SignedHere = false;   // 건물에 들 때마다 [+0xC0] 은 0 이다(0x0044E6AA)
        if (!PassFameGate(building, facility)) return;   // 문 앞에서 돌아섰다
        Greet(facility, building, arrived);
        TellNoHint(building, facility);
        if (Gone) return;   // 인사가 떠 있는 채로 네비게이션을 골라 출항했다 — 사진도 명령 창도 띄우지 않는다
        ShowPhoto(facility.Kind, building.Code);
        if (arrived) facility = ArrivalHarbor(facility);
        _openKind = facility.Kind;
        _pickedCode = building.Code;
        // 명령 창 제목은 건물 이름이다 — 원본도 "베렌의 탑", "홍경정" 으로 낸다.
        ShowMenu(() => BuildMenu(facility, building.Name, building.Code, building.TeachMask,
                                 building.Kind),
                 BuildingTrack(building.Code));
        MarkGateway(facility.Kind, arrived);
    }

    /// <summary>이 도시에서 「힌트가 없다」고 이미 귀띔한 건물 — 같은 건물에 다시 들 때마다 되풀이하지 않는다.</summary>
    private readonly HashSet<int> _noHintTold = [];

    /// <summary>
    /// 후원자가 앉은 건물인데 내밀 힌트가 없어 「설득」 줄이 빠지면 부관이 알려 준다(요청) — 원본은 말 없이 줄만 빠진다.
    /// 후원자 일뿐인 건물(상회 · 왕궁 따위)만이다 — 딴 일도 하는 건물은 흐린 「설득」 줄로 알린다(BuildMenu).
    /// 부관이 없으면 알림 상자로 낸다. 이 도시에 머무는 동안 건물마다 한 번이다.
    /// </summary>
    private void TellNoHint(CityBuildingTable.Building building, Facility facility)
    {
        if (PatronAt(building.Code, building.Kind) is not { } patron || Patrons.NoHintTip(patron) is not { } tip) return;
        // 딴 일도 하는 건물은 「설득」을 흐리게 남기는 것으로 알린다 — 그 일로 들를 때마다 부관이 말하면 성가시다.
        if (HasOtherWork(facility, TownStateOf(facility, building.Code, building.TeachMask, patron))) return;
        if (!_noHintTold.Add(building.Code)) return;
        if (_game.AideFace is { } aide) TalkDialog.Say(this, aide, "", tip);
        else NoticeDialog.Show(this, tip);
    }

    /// <summary>그 왕궁에 앉은 국왕의 얼굴. 모르면 null.</summary>
    private uint[]? RulerFaceOf(int code, string kind) =>
        PatronAt(code, kind) is { } ruler && _game.Sponsors?.FindByName(ruler.Name) is { } row
            ? _game.Faces?.TryGetBgra(row.Face, row.IsFemale)
            : null;

    /// <summary>왕궁의 건물 코드 — 문간 관문의 배수가 x100 이다(<c>0x00470AC0</c>).</summary>
    private const int PalaceCode = 2;

    /// <summary>교회의 건물 코드.</summary>
    private const int ChurchCode = 3;

    /// <summary>술집의 건물 코드.</summary>
    private const int TavernCode = 4;

    /// <summary>
    /// 건물에 들어가 있는 동안 도는 곡. 없으면(null) 도시 곡이 그대로 돈다.
    /// </summary>
    /// <remarks>
    /// 원본은 시설 갈래가 아니라 <b>건물 코드</b>로 가른다(<c>0x004929C4</c>) — 왕궁 2 는 소리
    /// <c>0x12</c>, 교회 3 은 <c>0x0E</c>, 술집 4 는 <c>0x14</c> 다. 왕궁과 술집은 도시 문화권이
    /// 0·1·2(이베리아·북유럽·지중해)일 때만 바뀌고(<c>0x00492B1B</c> · <c>0x00492B35</c> 의
    /// <c>test edi, edi</c>), 그 밖의 문화권에서는 문화권 곡이 그대로 돈다. 교회만 문화권을
    /// 안 가린다(<c>0x00492B2C</c>). 나설 때 문화권 곡으로 되돌리는 것은
    /// <c>0x00492BC1</c> 이다.
    /// </remarks>
    private int? BuildingTrack(int code) => code switch
    {
        PalaceCode => European ? BgmPlayer.PalaceTrack : null,
        ChurchCode => BgmPlayer.ChurchTrack,
        TavernCode => European ? BgmPlayer.TavernTrack : null,
        _ => null,
    };

    /// <summary>문화권이 유럽 셋(이베리아·북유럽·지중해)인지 — 왕궁·술집 곡의 조건이다.</summary>
    private bool European => _cultureNo is 0 or 1 or 2;

    /// <summary>지금 들어와 있는 시설 갈래 — 교회의 설득은 들머리 관문이 하나 더 있다(<c>0x004AE1F0</c>).</summary>
    private FacilityKind? _openKind;

    /// <summary>건물 표에 항구가 서 있는지 — 없으면 그림 아무 데나 눌러 항구에 든다.</summary>
    private readonly bool _harborPlaced;

    /// <summary>
    /// 건물 표에 항구가 없는 도시의 항구 차림표를 연다 — 그림 아무 데나 누르면 이리 온다.
    /// </summary>
    private void OpenBareHarbor(bool arrived)
    {
        var harbor = Facility.For("항구");
        GreetHarbor(arrived);
        var shown = arrived ? ArrivalHarbor(harbor) : harbor;
        ShowMenu(() => BuildMenu(shown, harbor.Name, HarborCode, 0, harbor.Name), BuildingTrack(HarborCode));
        MarkGateway(FacilityKind.Harbor, arrived);
    }

    /// <summary>
    /// 바다로 닿은 항구의 차림표 — 마지막 줄이 「마을로 돌아간다」 대신 「마을에 들어간다」다
    /// (<c>0x00477979</c>: 건물 <c>+0x98</c> 이 서 있으면 <c>0x00545368</c>, 아니면 <c>0x00545378</c>).
    /// </summary>
    private static Facility ArrivalHarbor(Facility harbor) =>
        harbor.Kind == FacilityKind.Harbor
            ? harbor with { Menu = [.. harbor.Menu[..^1], "마을에 들어간다"] }
            : harbor;

    /// <summary>항구·성문이 열렸으면 나설 때 할 말을 위해 적어 둔다. 딴 건물이면 지운다.</summary>
    private void MarkGateway(FacilityKind kind, bool arrived)
    {
        _gateway = kind is FacilityKind.Harbor or FacilityKind.Gate ? kind : null;
        _arrived = _gateway != null && arrived;
    }

    /// <summary>
    /// 도시에 닿았다 — <b>바다로 왔으면 항구 차림표가 먼저 뜬다</b>. 뭍으로 왔으면 성문을
    /// 저절로 지나 부관 인사만 하고 도시 그림이다.
    /// </summary>
    /// <remarks>
    /// 원본은 닿을 때 들어온 건물을 「닿아서 들어옴」(<c>+0x98</c>)으로 돌린다(<c>0x004A2530</c>).
    /// 성문(코드 10)이면 차림표 없이 곧장 나서기 갈래(<c>0x004A2740</c> → 칸 10 <c>0x00468790</c>)를
    /// 돌고(<c>0x004A2612</c>), 항구면 차림표를 연다. 그 차림표에서 「마을에 들어간다」를 골라야
    /// 같은 칸 10 이 돌아 부관이 「이 마을에서 잠깐 쉽시다」 한다.
    /// </remarks>
    public void Arrive(bool bySea)
    {
        if (!bySea)
        {
            _pickedCode = GateCode;   // 글쇠 고르기는 들어온 성문에서 시작한다(0x00492CCA)
            // 뭍으로 닿으면 성문에 든 사건(갈래 3, 건물 10)을 이야기 대본에 먼저 올린다(0x004A2612 → 0x004AB5A0(도시, 10)) —
            // 결과 1 이면 성문을 지나지 못한다(0x004A262C). 「이국인을 들여보낼 수는 없다!」(PCQ 8 · PHT 10) 따위다.
            if (CheckStory(GateCode)) return;
            LeaveGateway(FacilityKind.Gate, arrived: true);
            return;
        }

        foreach (var building in Standing(_cityId))
            if (Facility.For(building.Kind, building.Code).Kind == FacilityKind.Harbor)
            {
                Enter(building, arrived: true);
                return;
            }
        if (!_harborPlaced) OpenBareHarbor(arrived: true);
    }

    /// <summary>
    /// 항구·성문을 나서 마을로 든다 — 칸 10(<c>0x00468790</c>)이다. 부관이 있을 때만 말한다(<c>0x004696B0</c>).
    /// </summary>
    /// <remarks>
    /// <code>
    ///   닿아서 들어왔으면(+0x98)
    ///     0x004687B0  항구이고 모항이면  rand(2) 로 0x00551960 · 0x00551980
    ///     0x004687E5  그 밖이면          0x005519A0 「제독, 이 마을에서 잠깐 쉽시다.」
    ///     0x0046885F  모항 악명 3000 넘으면 병사가 막는다(0x0046B980)
    ///   아니면(마을에서 걸어 들어왔다 나간다)
    ///     0x00468874  성문이면 0x005519C0 「출발할 때는…」, 항구면 0x005519F0 「출항할 때에는…」
    /// </code>
    /// 적대 도시 차림표(<c>0x004687FD</c>)는 이 칸 안에서 돈다 — <b>뭍으로 온 성문</b>은 도시 그림을
    /// 열기 전에 이미 봤고(<c>WorldMapWindow.PassGate</c>), <b>배로 닿은 항구</b>는 배를 댈 때 출입여부
    /// 2 만 봤으므로(<c>0x004770BD</c>) 여기서 「마을에 들어간다」를 고를 때 1 을 본다.
    /// </remarks>
    private void LeaveGateway(FacilityKind kind, bool arrived)
    {
        bool harbor = kind == FacilityKind.Harbor;
        if (!arrived)
        {
            if (_game.AideFace is { } face)
                TalkDialog.Say(this, face, "", harbor
                    ? "출항할 때에는 말해 주십시오. 곧 준비하겠습니다."
                    : "출발할 때는 말해 주십시오. 곧 준비하겠습니다.");
            return;
        }

        // 배로 닿아 항구에서 마을로 드는 문 — 출입여부 1 은 항구까지만 열고 마을은 막는다.
        if (harbor && !PassTownGate()) return;

        // 뭍으로 닿아 성문을 지나 마을에 들면 성문 칸 5(0x004686F0)가 0x004A2AD0(10, 2)를 돌려 삐짐을
        // 다 푼다. 배로 닿은 항구는 닿을 때 0x004A2AD0(10, 1)(0x004770F2)이라 안 푼다.
        if (!harbor) _player.ClearSulks();

        if (_game.AideFace is { } aideFace)
            TalkDialog.Say(this, aideFace, "",
                harbor && _cityId == _player.HomePort
                    ? _game.Random.Next(2) == 0
                        ? "제독, 역시 모항이 좋군요." : "모항에 돌아오면 안심되는군요."
                    : "제독, 이 마을에서 잠깐 쉽시다.");
        if (Gone) return;   // 이 말이 떠 있는 채로 네비게이션을 골라 출항했다

        // 악명이 3000 을 넘으면 <b>모항</b>에 닿을 때 병사가 막아선다(0x0046885D).
        if (_player.Infamy > Standoff.VillainInfamy && _cityId == _player.HomePort)
        {
            Villain(harbor, harbor ? HarborCode : GateCode);
            return;
        }

        AmbientFolk();
    }

    /// <summary>
    /// 배로 닿은 항구에서 마을로 드는 문(<c>0x004687FD</c>) — 출입여부가 0 보다 크면 적대 차림표가 뜬다.
    /// 뚫었으면 참. 물러섰으면 항구 차림표를 도로 열어 두고 거짓 — 출항은 할 수 있어야 한다.
    /// </summary>
    /// <remarks>
    /// 조약은 여기서 다시 안 본다 — 배를 댈 때 이미 봤다(<c>WorldMapWindow.PassGate</c>).
    /// 도시 그림은 이미 떠 있으므로 차림표만 그 위에 낸다. 잠입하다 잡혀 죽으면 게임 오버다.
    /// </remarks>
    private bool PassTownGate()
    {
        int nation = _game.CityRows?.NationOf(_cityId) ?? -1;
        int entry = Standoff.GateEntryOf(_player, _game.Nations, nation, _game.FlagNation);   // 후원자 나라는 연다
        if (nation < 0 || !Standoff.Barred(entry, byLand: true)) return true;

        var end = HostileCityMenu.Run(this, _game, _cityId, _cityName, byLand: true, inCity: true, stage: this);
        if (end.GameOver)
        {
            GameOverDialog.Show(this, _game.EventStills, end.Picture, bgm: _game.Bgm);
            if (Owner is WorldMapWindow map) Dispatcher.BeginInvoke(map.ReturnToTitle);
            return false;
        }
        if (end.Entered) return true;

        // 들켜 달아났거나 추방·벌금을 받았으면 마을을 떠난다 — 원본은 +0xA0 이 서 있으면 항구 차림표를
        // 닫고(0x004779C0 의 줄 7 → 0x004A2740 이 1 을 돌려준다) 도시 화면까지 끝낸다(0x004A26CA).
        // 닿자마자 뜬 항구에서 곧장 나가는 것이라 출항과 같이 나오는 열흘은 없다(0x00477319).
        if (end.MustLeave)
        {
            Sailed = true;
            SailedOnArrival = true;
            _gateway = null;
            // 추방되며 게임이 첫 화면으로 돌아가는 따위로 이미 닫히는 중일 수 있다(Window.InternalClose 가 던졌다).
            GameWindow.TryClose(this);
            return false;
        }

        // 물러섰다 — 항구 차림표로 되돌아간다. 다시 「마을에 들어간다」를 고르면 또 뜬다(0x004A5669 는 남기는 것이 없다).
        ReopenArrivalHarbor();
        return false;
    }

    /// <summary>배로 닿은 항구 차림표를 인사 없이 도로 연다 — 성문 앞에서 물러선 뒤다.</summary>
    private void ReopenArrivalHarbor()
    {
        foreach (var building in Standing(_cityId))
        {
            var facility = Facility.For(building.Kind, building.Code);
            if (facility.Kind != FacilityKind.Harbor) continue;
            _openKind = facility.Kind;
            _pickedCode = building.Code;
            var shown = ArrivalHarbor(facility);
            ShowMenu(() => BuildMenu(shown, building.Name, building.Code, building.TeachMask, building.Kind),
                     BuildingTrack(building.Code));
            MarkGateway(FacilityKind.Harbor, arrived: true);
            return;
        }
        var harbor = Facility.For("항구");
        var bare = ArrivalHarbor(harbor);
        ShowMenu(() => BuildMenu(bare, harbor.Name, HarborCode, 0, harbor.Name), BuildingTrack(HarborCode));
        MarkGateway(FacilityKind.Harbor, arrived: true);
    }

    /// <summary>
    /// 닿아서 마을에 들면 <b>누르지 않아도</b> 마을 사람이 한 마디 할 때가 있다(<c>0x00492BD0</c>).
    /// </summary>
    /// <remarks>
    /// <code>
    ///   0x00492BDC  닿음(0x005B6384)이 서 있고 나온 건물이 항구(0)·성문(10)일 때
    ///   0x00492C01  rand(5) == 0
    ///   0x00492C5B  그 고장 말 수준(0x00478050)이 2 이상
    ///   0x00492C60  갈래 표 0x0056A0D0(100·101·102·200·201·202) 가운데 이 도시에 있는 것에서 rand
    /// </code>
    /// 그 뒤는 누른 것과 같다(<see cref="TalkToFolk"/>). 말 수준은 누를 때처럼 제독 것으로 본다.
    /// </remarks>
    private void AmbientFolk()
    {
        if (_random.Next(5) != 0) return;

        int language = _game.Nations?.Find(_game.CityRows?.NationOf(_cityId) ?? -1)?.Language ?? -1;
        int mine = language >= 0 && language < Skill.Languages.Length
            ? _player.SpeaksOf(Skill.Languages[language]) : Skill.MaxLevel;
        if (mine < 2) return;

        // 갈래마다 표에서 처음 걸리는 사람이다(0x00473800).
        var here = (_game.TownFolk?.InCity(_cityId) ?? [])
            .GroupBy(f => f.Kind).OrderBy(g => g.Key).Select(g => g.First()).ToList();
        if (here.Count == 0) return;
        TalkToFolk(here[_random.Next(here.Count)]);
    }


    /// <summary>
    /// 뭍의 추격 — 배신한 후원자의 보복(<c>0x00450140</c>). 건물에 못 들어가게 됐으면 true.
    /// </summary>
    /// <remarks>
    /// 뒤쫓는 후원자(원래 기한이 지난 배신) 가운데 <b>이 도시와 나라가 같은</b> 사람만 본다.
    /// <code>
    ///   그중 성미[2] == 2(집착)가 있으면 도둑 (0x00450060)
    ///     rand(3) == 0 이고 보관품이나 예금이 있으면 — 보관품은 칸마다 1/3 로 사라지고 예금은 30% 만 남는다
    ///     「여보, 미안해요. 내가 없는 동안 도둑이 들었어요!」 / 「도둑이 들었습니다. 스폰서의 보복이겠지요.」
    ///   아니면 현상금 사냥꾼 (0x0044FEB0) — rand(100) &gt; 운 + 1 이면
    ///     「어이... 저 자, 벽보의...」「확실히...」 부관 「왠지 분위기가 않좋군요, 도망칩시다.」
    ///     r = rand(100) — r ≤ 96 이고 체력 + 1 &gt; r 이면 달아난다 「후우~, 더 이상 쫓아오지 않는군요 …」
    ///     r &gt; 96 이면 곧바로 붙잡힌다, 아니면 일기토(인물 268) — 지면 붙잡힌다
    ///     붙잡히면 「좋아, 상금 걸린 자를 붙잡았다!」 → 후원자 「정신이 드나? …」 → GAME OVER
    /// </code>
    /// 일기토에 져서 베이면(결과 3) 붙잡는 말 없이 곧바로 게임이 끝난다(<c>0x0044FFBE</c> 의 <c>0x0044AF40(4)</c>).
    /// </remarks>
    private bool Ambushed()
    {
        int nation = _game.CityRows?.NationOf(_cityId) ?? -1;
        if (nation < 0) return false;

        var hunters = _player.Pursuers
            .Select(b => (Betrayal: b, Sponsor: _game.Sponsors?.FindByName(b.Sponsor)))
            .Where(p => p.Sponsor is { } s && s.Nation == nation)
            .ToList();
        if (hunters.Count == 0) return false;

        var dice = _game.Random;
        var aide = _game.AideFace;

        // 가) 집착하는 후원자가 있으면 도둑을 보낸다.
        if (hunters.Any(h => PatronMenu.SponsorFortune(h.Sponsor)[2] == 2))
        {
            if (dice.Next(3) != 0 || (_player.Stored.Count == 0 && _player.Savings == 0)) return false;

            var stolen = new List<string>();
            for (int i = _player.Stored.Count - 1; i >= 0; i--)
                if (dice.Next(3) == 0)
                {
                    int item = _player.Stored[i];
                    stolen.Insert(0, _game.Items?.Find(item)?.Name ?? $"아이템 {item}");
                    _player.LoseStored(i);
                }
            int savedBefore = _player.Savings;
            _player.LoseSavings(30);
            int taken = savedBefore - _player.Savings;

            if (_player.Spouse.Length > 0)
                TalkDialog.Say(this, WifeFace(), "", "여보, 미안해요. 내가 없는 동안 도둑이 들었어요!");
            else
                TalkDialog.Say(this, aide, "", "도둑이 들었습니다. 스폰서의 보복이겠지요.");

            // 원본은 무엇을 잃었는지 말하지 않는다 — 알 수 없다는 제보(버그 리포트 #124 · #125)로 알려 준다.
            var lost = new List<string>();
            if (stolen.Count > 0)
            {
                string names = string.Join(" · ", stolen);
                lost.Add($"보관품 {names}{GameUi.Josa(names, "을", "를")} 도둑맞았습니다.");
            }
            if (taken > 0) lost.Add($"예금에서 금화 {taken:N0}닢을 도둑맞았습니다.");
            NoticeDialog.Show(this, lost.Count > 0 ? string.Join("\n", lost) : "다행히 없어진 것은 없습니다.");
            return true;
        }

        // 나) 현상금 사냥꾼.
        // 운 굴림은 동전으로 보인다 — 비켜 가도 돈다(0x0044FEE1 → 0x004A6380).
        bool dodged = dice.Next(100) <= _player.AbilityOf(Ability.Luck) + 1;
        PlayMpEffect(EffectAnim.Coin, dodged);
        if (dodged) return false;

        GameDialog.Show(this, "어이... 저 자, 벽보의...");
        GameDialog.Show(this, "확실히...");
        TalkDialog.Say(this, aide, "", "왠지 분위기가 않좋군요, 도망칩시다.");

        int r = dice.Next(100);
        // 달아나는 굴림은 짐 싣기 벌(0번)로 보인다(0x0044FF7F → 0x004A6120).
        PlayMpEffect(EffectAnim.Load, r <= 96 && _player.AbilityOf(Ability.Body) + 1 > r);
        if (r <= 96 && _player.AbilityOf(Ability.Body) + 1 > r)
        {
            TalkDialog.Say(this, aide, "", "후우~, 더 이상 쫓아오지 않는군요. 제독, 여긴 너무 위험합니다. 빨리 마을을 떠납시다.");
            return true;
        }

        if (r <= 96)
        {
            // 판 결과 0·1 이면 달아나고, 2(졌지만 살았다)면 붙잡히고, 3(베였다)이면 붙잡는 말도 없이
            // 곧바로 게임이 끝난다(0x0044FFAF → 0x0044FFBE 의 0x0044AF40(4)).
            switch (HunterDuel())
            {
                case null or true:
                    TalkDialog.Say(this, aide, "", "후우~, 더 이상 쫓아오지 않는군요. 제독, 여긴 너무 위험합니다. 빨리 마을을 떠납시다.");
                    return true;
                case false when _huntSlain:
                    EndGame();
                    return true;
            }
        }

        var boss = hunters[dice.Next(hunters.Count)].Sponsor!.Value;
        GameDialog.Show(this, "좋아, 상금 걸린 자를 붙잡았다!");

        // 붙잡혀 깨어났을 때의 말도 말투 세 벌이다(0x0045000A · 0x00450005 · 0x00450000).
        var sponsorRow = _game.Sponsors?.FindByName(boss.Name);
        int style = sponsorRow is { IsFemale: true } ? 1
                  : sponsorRow is { JobCode: >= 18 and <= 21 } ? 2 : 0;
        TalkDialog.Say(this, _game.Faces?.TryGetBgra(boss.Face, boss.IsFemale), "", style switch
        {
            1 => "정신이 드십니까? 용서를 빌면 눈감아 드리려 했건만 안된 일이라고 생각합니다.",
            2 => "겨우 정신이 들었나? 어이없군, 한마디 용서를 빌었다면 끝났을 일을..., 정말 성가시게도 했군.",
            _ => "정신이 드나? 바보같은 녀석, 얌전히 용서를 빌었더라면 도와 주었을 것을..., 쓸데없는 수고를 하게 하다니!",
        });
        GameOverDialog.Show(this, _game.EventStills, GameOverDialog.MutinyLost, bgm: _game.Bgm);
        if (Owner is WorldMapWindow map) Dispatcher.BeginInvoke(map.ReturnToTitle);
        return true;
    }

    /// <summary>
    /// 모항이 등을 돌린다(<c>0x0046B980</c>) — 악명 3000 을 넘으면 병사가 일기토를 건다.
    /// </summary>
    /// <remarks>
    /// 막는 말은 둘 가운데 굴려 고르고 <b>문지기 얼굴</b>로 나온다. 지면(판 결과 2·3) 게임이 끝나고
    /// (<c>0x0046B894</c> 가 상태 4 로 끝낸다), 이기면 처형·놓아 준다·모두 뺏는다를 고른다 — 처형(결과 0)이면
    /// 악명이 말없이 500 오르고(<c>0x004697C0(1, 500)</c>), 그 밖(결과 1)은 악명이 안 오른다.
    /// </remarks>
    private void Villain(bool harbor, int code)
    {
        var dice = _game.Random;
        var face = _game.SpeakerFace(code, _cultureNo);
        TalkDialog.Say(this, face, "", Standoff.VillainWords[dice.Next(Standoff.VillainWords.Length)]);

        var (body, might, sword, luck) = Standoff.SoldierOf(dice);
        var foe = new Engine.Town.Duel.Fighter(Standoff.SoldierName(harbor), body, might, sword, luck, 0, 0);
        var mine = new Engine.Town.Duel.Fighter(_player.CallName.Length > 0 ? _player.CallName : "제독",
            _player.AbilityOf(Ability.Body), _player.AbilityOf(Ability.Might),
            _player.LevelOf(Skill.Names[Skill.Sword]), _player.AbilityOf(Ability.Luck), 0, 0);

        // 무기·방어구는 판을 지을 때 쥔다 — 내 쪽은 지닌 것, 병사는 그 벌로 굴린다(0x004A8829 · 0x004A89D4).
        var duel = new Engine.Town.Duel(Engine.Town.Duel.Equipped(mine, _player.Items, _game.Items),
                                        Engine.Town.Duel.Armed(foe, FighterSprites.SetForCulture(_cultureNo),
                                                               new GameRandom(Environment.TickCount), _game.Items),
                                        _player.Items.Contains(Engine.Town.Duel.EdithShieldId),
                                        Environment.TickCount);
        bool won = DuelDialog.Show(this, duel, new GameRandom(Environment.TickCount), face,
                                   _game.Fighters, FighterSprites.SetForCulture(_cultureNo),
                                   myFace: _game.Faces?.TryGetBgra(
                                       PortraitAges.At(_player.Face, _player.Age, false, _game.Faces),
                                       female: false),
                                   arena: DuelArt.Field, bgm: _game.Bgm);
        _player.Hurt(duel.BodyLost);

        if (won)
        {
            // 성문 앞 판은 무대 1(초원)이라 「처형한다」 한 줄뿐이다(0x004A847A).
            if (Guests.Triumph(TavernMenu.BrawlPerson, face, new GameRandom(Environment.TickCount),
                               indoors: false) == 0)
                _player.Infamy += Standoff.VillainInfamyUp;
            return;
        }

        // 성문 앞 병사와의 판은 종류 6 이라 도망도 용서도 없다(0x004A9EDE).
        TavernMenu.LostDuel(this, _player, duel, face, new GameRandom(Environment.TickCount),
                            mateFought: false, canFlee: false, canSpare: false);
        GameOverDialog.Show(this, _game.EventStills, GameOverDialog.MutinyLost, bgm: _game.Bgm);
        if (Owner is WorldMapWindow map) Dispatcher.BeginInvoke(map.ReturnToTitle);
    }

    /// <summary>
    /// 현상금 사냥꾼(인물 268)과 일기토. 이기면 true, 지면 false, 판을 못 열면 null.
    /// 지면 여느 일기토처럼 도망·용서·죽음 말이 나고, 죽음이면 <see cref="_huntSlain"/> 이 선다.
    /// </summary>
    private bool? HunterDuel()
    {
        const int hunter = Engine.Sea.Encounter.ChaserLeader;
        var row = PersonTable.Open()?.Find(hunter);
        if (row == null || row.Stats.Length < 5) return null;

        int sword = row.Skills.Length > Skill.Sword ? row.Skills[Skill.Sword] : 0;
        var foe = new Engine.Town.Duel.Fighter(row.Name, row.Stats[0], row.Stats[2], sword, row.Stats[4], 0, 0);
        var mine = new Engine.Town.Duel.Fighter(_player.CallName.Length > 0 ? _player.CallName : "제독",
            _player.AbilityOf(Ability.Body), _player.AbilityOf(Ability.Might),
            _player.LevelOf(Skill.Names[Skill.Sword]), _player.AbilityOf(Ability.Luck), 0, 0);

        var dice = new GameRandom(Environment.TickCount);
        // 무기·방어구는 판을 지을 때 쥔다(0x004A8829 · 0x004A89D4).
        var duel = new Engine.Town.Duel(Engine.Town.Duel.Equipped(mine, _player.Items, _game.Items),
                                        Engine.Town.Duel.Armed(foe, FighterSprites.SetForCulture(_cultureNo),
                                                               dice, _game.Items),
                                        _player.Items.Contains(Engine.Town.Duel.EdithShieldId),
                                        Environment.TickCount);
        var face = _game.PersonFace(hunter);
        DuelDialog.Show(this, duel, dice, face, _game.Fighters, FighterSprites.SetForCulture(_cultureNo),
                        myFace: _game.Faces?.TryGetBgra(PortraitAges.At(_player.Face, _player.Age, false, _game.Faces),
                                                        female: false),
                        // 추격대는 든 건물에 따라 무대가 갈린다(0x004A2D92) — 술집·여관이면
                        // 문화권 배경이고 그 밖에는 초원이다.
                        arena: _openKind == FacilityKind.Tavern || _openKind == FacilityKind.Inn
                                   ? DuelArt.TavernFor(_cultureNo) : DuelArt.Field,
                        bgm: _game.Bgm);
        _huntSlain = false;
        if (duel.Won != true && TavernMenu.LostDuel(this, _player, duel, face, dice, mateFought: false, game: _game))
        {
            _huntSlain = true;
            return false;
        }
        _player.Hurt(duel.BodyLost);
        return duel.Won;
    }

    /// <summary>현상금 사냥꾼에게 져서 베였다 — 판 결과 3 이다.</summary>
    private bool _huntSlain;

    /// <summary>
    /// 이 마을 자택으로 곧바로 들어선다. 새 판이 시작될 때 쓴다 —
    /// <b>원본도 판을 열면 자택 명령 창이 이미 떠 있다.</b>
    /// </summary>
    /// <remarks>자택이 없는 마을이면 아무 일도 없다(고향이 아닌 데서 부를 일은 없다).</remarks>
    public void EnterHome()
    {
        foreach (var building in _table.InCity(_cityId))
            if (Facility.For(building.Kind, building.Code).Kind == FacilityKind.Home) { Enter(building); return; }
    }

    /// <summary>
    /// 건물 자체가 발견물이면 들어서는 그 자리에서 발견한다 — 세비야 교회가 51번
    /// 히랄다탑이다.
    /// </summary>
    /// <remarks>
    /// 발견물 번호도 그림 번호도 <b>건물 표</b>가 들고 있다(<c>+0x1C</c>, <c>+0x14</c>).
    /// 바다에서 하는 판정(<see cref="DiscoveryLog.At"/>)과는 길이 아주 다르다 — 이런 것들은
    /// 지도에 사각형이 없어(<c>-1</c>) 자리로는 영영 안 잡힌다.
    ///
    /// 힌트로 열리는 것도 있으므로 <see cref="DiscoveryLog.IsOpen"/> 을 거친다.
    ///
    /// 원본은 대본의 결과 코드(밑값 2)로 <b>건물에 들지</b>를 가른다(<c>0x00492B06</c>):
    /// <code>
    ///   0 · 1   발견물 줄 +0x17 비트 0(깃발 0x0100)을 세우고 건물에 든다 — 그 사건은 다시 안 뜬다
    ///   2       안 든다 — 발견 장면만 보고 도시 그림으로 돌아간다
    ///   그 밖   건물에 든다
    /// </code>
    /// 예전에는 발견하고 나서 곧장 인사와 차림표로 이어졌다.
    /// </remarks>
    /// <summary>발견 대본을 도시 그림을 파랗게 덮은 채로 돌린다. 대본이 있었으면 true.</summary>
    private bool RunShaded(int discovery)
    {
        Shade(true);
        try { return Engine.Disev.DisevRunner.Run(this, _game, discovery); }
        finally { Shade(false); RefreshShipLabel(); }   // 찾았으면 발견물 수도 곧바로 는다
    }

    /// <returns>건물에 들어가도 되면 true — 발견할 것이 없었으면 늘 true 다.</returns>
    private bool Discover(CityBuildingTable.Building building)
    {
        if (!building.IsDiscovery) return true;
        if (_game.Discoveries is not { } log) return true;
        if (log.Table.Find(building.Discovery) is not { } row) return true;
        if (!log.CanFire(_player, row)) return true;   // 0x00492A79 → 0x004AAD20
        // 대본 조건이 안 맞으면(힌트가 없으면) 아무 일도 없다 — 그냥 발견으로 넘기지 않는다(바다 발견과 같다).
        if (Engine.Disev.DisevRunner.Probe(this, _game, row.Id) == Engine.Disev.DisevRunner.ScriptState.Held) return true;

        // 발견 대본(DISEV)이 있으면 <b>그것이 다 한다</b> — 동영상 · 대사 · 육상전까지. 바다·뭍 발견
        // (WorldMapWindow.CheckDiscovery)과 같은 길이다. 예전에는 건물 발견만 그림 한 장으로 끝내서
        // 파르테논 신전에서 동영상도 육상전도 안 났다.
        // 대본이 도는 동안 도시 그림이 파래진다 — 바다·뭍 발견의 지도(WorldMapWindow.Tint)와 같은 몫이다.
        bool scripted = RunShaded(row.Id);
        // 대본이 게임 오버로 끝났으면(파르테논 육상전에서 전멸하거나 물러나 저주를 받으면) 발견을
        // 적지 않고 게임을 끝낸다 — 바다·뭍 발견과 같은 차례다(WorldMapWindow.CheckDiscovery).
        if (Engine.Disev.DisevRunner.LastEndedInGameOver)
        {
            GameOverDialog.Show(this, _game.EventStills, Engine.Disev.DisevRunner.LastGameOverPicture, bgm: _game.Bgm);
            if (Owner is WorldMapWindow map) Dispatcher.BeginInvoke(map.ReturnToTitle);
            return false;
        }

        // 대본이 돌았으면 발견·물건은 대본의 01 0B 가 준다(0x0048D3F0 은 따로 안 적는다).
        if (!scripted) log.Discover(_player, row.Id);
        Engine.Discovery.DiscoveryLog.Settle(_player, row.Id, scripted);   // 0x00492B49

        // 대본이 없을 때만 그림 한 장으로 알린다.
        // 원본 문구는 "%s%s 발견했다!"(0x00544720) 다 — 이름 뒤에 을/를 이 붙는다.
        if (!scripted)
            DiscoveryDialog.Show(this, _game.Stills, building.Picture,
                                 $"{row.Name}{GameUi.Josa(row.Name, "을", "를")} 발견했다!");

        // 대본이 없으면 결과가 밑값 2 그대로라 안 든다.
        return scripted && Engine.Disev.DisevRunner.LastResult != 2;
    }

    /// <summary>
    /// 도시에 <b>들어서는 것으로</b> 발견되는 것 — 인도(2)·향료제도(4)·중국(5)·지팡그(8) 따위다.
    /// 게임 오버로 끝났으면 true.
    /// </summary>
    /// <remarks>
    /// 도시 화면을 열 때(<c>0x00492430</c>) HP 를 보고 부관이 쉬라 한 뒤에 돈다(<c>0x004928BB</c>) —
    /// 도시 표 <c>+0x64</c> 의 발견물 넷(<see cref="CityExeTable.DiscoveriesOf"/>)을 차례로 돌며 열려 있고
    /// 아직 못 찾은 것(<c>0x004AAD20</c>)이면 그 번호의 발견 대본을 튼다. 이런 발견물은 지도에 사각형이
    /// 없어(<c>-1</c>) 바다 판정(<see cref="DiscoveryLog.At"/>)으로는 영영 안 잡힌다 — 예전에는 인도항로
    /// 계약을 맺고 캘리컷에 들어가도 아무 일이 없었다. 대본이 결과 0·1 로 끝나면 원본은 발견물 줄의
    /// <c>+0x17</c> 비트 0(깃발 <c>0x0100</c>)을 세워(<c>0x0049294A</c>) 그 사건을 다시 안 튼다.
    /// 거르는 것은 바다 판정과 같은 <see cref="DiscoveryLog.CanFire"/> 다.
    /// </remarks>
    public bool DiscoverOnEntry()
    {
        if (_game.Discoveries is not { } log) return false;
        if (_game.CityRows is not { } rows) return false;

        foreach (int id in rows.DiscoveriesOf(_cityId))
        {
            if (log.Table.Find(id) is not { } row) continue;
            if (!log.CanFire(_player, row)) continue;   // 0x004928D8 → 0x004AAD20
            // 대본 조건이 안 맞으면 넘긴다 — 그냥 발견으로 넘기지 않는다.
            if (Engine.Disev.DisevRunner.Probe(this, _game, row.Id) == Engine.Disev.DisevRunner.ScriptState.Held) continue;

            // 대본이 있으면 그것이 다 한다 — 대사 · 음원 · 아이템 · 발견까지(바다·건물 발견과 같은 길이다).
            bool scripted = RunShaded(row.Id);
            if (Engine.Disev.DisevRunner.LastEndedInGameOver)
            {
                GameOverDialog.Show(this, _game.EventStills, Engine.Disev.DisevRunner.LastGameOverPicture, bgm: _game.Bgm);
                if (Owner is WorldMapWindow map) Dispatcher.BeginInvoke(map.ReturnToTitle);
                return true;
            }

            // 대본이 없을 때만 여기서 적고 알린다 — "%s%s 발견했다!"(0x00544720).
            if (!scripted)
            {
                log.Discover(_player, row.Id);
                string found = $"{row.Name}{GameUi.Josa(row.Name, "을", "를")} 발견했다!";
                MoviePlayer.Play(this, DiscoveryDialog.MovieOf(_game.Directory, row.Movie), _game.Bgm);
                if (row.Movie >= 0) NoticeDialog.Show(this, found);
                else DiscoveryDialog.Show(this, _game.Stills, row.Picture, found);
            }
            Engine.Discovery.DiscoveryLog.Settle(_player, row.Id, scripted);   // 0x0049294A
        }
        return false;
    }

    /// <summary>
    /// 초심자(EASY) 캐릭터의 개인 퀘스트라인(이야기0·이야기1) 한 장면을 체크한다.
    /// </summary>
    /// <remarks>
    /// 건물에 들어서는 <b>맨 첫머리</b>에서 건다(원본의 <c>0x004AB5A0</c>). 장면이 결과 코드 1(<c>4D</c>)로
    /// 끝났으면 true — 그러면 부르는 쪽은 문간 관문도 차림표도 안 연다.
    /// 이야기0/1 은 발견물 표에 없는 대신 <see cref="Engine.Discovery.StoryLog"/> 가 건물·도시·
    /// 연도·명성 같은 조건을 그때그때 살펴 지금 틀 장면을 찾아 준다. 새로운 주인공(NORMAL)은
    /// <see cref="Player.ActiveStoryBook"/> 이 없어 곧장 지나간다.
    /// </remarks>
    private bool CheckStory(int building) =>
        RunStory(Engine.Disev.DisevEvent.EnterBuilding(_cityId, building));

    /// <summary>이야기 대본을 그 사건으로 한 장면 돌린다. 결과 1 로 끝나 부른 쪽이 물러서야 하면 true.</summary>
    private bool RunStory(Engine.Disev.DisevEvent ev)
    {
        // 개인 이야기가 먼저 — 장면이 돌아 건물을 막았으면 전역 대본은 안 본다.
        if (_player.ActiveStoryBook is { } own && RunBook(ev, own)) return true;
        // 전역 대본(모드 「작위」 따위) — 직업과 상관없이 돈다.
        foreach (string global in Engine.Discovery.StoryLog.GlobalBooks())
            if (RunBook(ev, global)) return true;
        return false;
    }

    /// <summary>그 책을 그 사건으로 한 장면 돌린다. 결과 1 로 끝나 부른 쪽이 물러서야 하면 true.</summary>
    private bool RunBook(Engine.Disev.DisevEvent ev, string book)
    {
        if (Engine.Discovery.StoryLog.NextPart(_player, _game, ev, book) is not { } part) return false;

        Engine.Disev.DisevRunner.Run(this, _game, book, part, ev);
        Engine.Discovery.StoryLog.Advance(_player, _game, book, part);

        if (Engine.Disev.DisevRunner.LastEndedInGameOver)
        {
            GameOverDialog.Show(this, _game.EventStills, Engine.Disev.DisevRunner.LastGameOverPicture, bgm: _game.Bgm);
            if (Owner is WorldMapWindow map) Dispatcher.BeginInvoke(map.ReturnToTitle);
            return true;
        }
        // 결과 코드가 1(4D)일 때만 건물에 못 든다(0x004AB4AC). 도서관 안내처럼 말만 하고 끝나면 그대로 들어간다.
        return Engine.Disev.DisevRunner.LastResult == 1;
    }

    /// <summary>한 장이 머무는 참. 다섯 장을 이으면 1.1초쯤 된다.</summary>
    private static readonly TimeSpan FrameSpan = TimeSpan.FromMilliseconds(220);

    private bool _playing;

    /// <summary>
    /// 후원자가 앉은 건물의 <b>명성 관문</b>. 통과하면 true, 문 앞에서 돌아섰으면 false 다.
    /// </summary>
    /// <remarks>
    /// 명성이 모자라면 설득이 엎어지고 <b>명령 창이 아예 안 열린다</b> — 원본도 그 자리에서
    /// 도시 그림으로 돌아가고 집사가 돌려보내는 소리(효과음 파트 1)를 낸다.
    ///
    /// <b>왕궁과 교회는 뺀다.</b> 그 둘은 후원자를 못 만나도 건물 자체에는 들어간다 —
    /// 왕궁에는 알현·의뢰 같은 제 줄이 있고 교회는 수련하는 데다. 막히는 것은 후원자만
    /// 앉아 있는 곳(총독부·상관·저택 따위)이다.
    /// </remarks>
    private bool PassFameGate(CityBuildingTable.Building building, Facility facility)
    {
        var patron = PatronAt(building.Code, building.Kind);
        if (patron == null) return true;

        // <b>교회만</b> 문에서 안 본다. 교회는 수련하는 데라 후원자를 못 만나도 들어가고,
        // 명성 관문은 "설득" 을 누를 때 집사가 대신 본다(<see cref="PatronMenu.Persuade"/> ·
        // 게임 0x004AE1F0).
        //
        // <b>왕궁은 막는다.</b> 후원자가 앉은 건물들과 한 벌이다 — 원본도 그 다섯 벌의
        // 가상함수표 첫 칸이 다 0x0040D370(문간 관문)이다(볼트 22 참고). 한때 왕궁까지
        // 빼 두었는데 그것이 틀렸다.
        if (facility.Kind is FacilityKind.Church) return true;

        // <b>이미 만난 후원자면 문을 안 본다.</b> 원본의 관문(0x0044E740)은 후원자 +0x28 비트 15(첫 알현 전)가
        // 서 있을 때만 명성을 잰다(vtbl+0x34 = 0x004AD800). 첫 알현(0x004AE595)이나 이야기 대본의 38 12 가
        // 그 비트를 지운다 — 라몬의 파브리스, 에밀리오의 에란쪼가 명성 없이 열리는 까닭이다.
        if (_game.HasMetPatron(patron.Name)) return true;

        // <b>작위를 받은 사람은 본국 수도 왕궁의 문을 안 본다</b>(모드 「작위」, 원본에 없다). 작위 장면은 문간보다 먼저 돌고
        // 건물을 나서므로(CheckStory), 국왕이 기사로 서임해 놓고 다음에 들면 문지기가 명성으로 내쫓았다(버그 리포트 #5).
        if (building.Code == PalaceCode && Engine.Town.Nobility.Enabled && _player.NobleRank > 0
            && Engine.Town.Nobility.InHomeCapital(_game))
            return true;

        // 안목에 거는 배수가 건물마다 다르다 — 왕궁(코드 2)은 0x00470AC1 의 x100, 저택(12~15)은
        // 0x0040D371 의 x70 이다(0x0044E740: 안목 x 배수 ≤ 명성이면 통과). patrons.json 의 fame 은 x70 값이다.
        var row = _game.Sponsors?.FindByName(patron.Name);
        int eye = row?.Eye ?? patron.Fame / 70;
        bool passed = row is { HasMeetFame: true } own
            ? _player.Fame >= own.MeetFame                       // 표에 따로 적은 만나는 명성(원본에 없다)
            : _player.Fame >= eye * (building.Code == PalaceCode ? 100 : 70);

        PlayFameCheck(passed);

        if (passed) return true;

        _game.Sfx?.Play(SoundBank.TurnedAwayPart);

        // 문지기가 내쫓는다. 얼굴은 그 건물의 화자 그대로다 — 원본도 시설 객체가 든
        // 같은 얼굴을 쓴다(0x0040D385 가 +0x84 를 넘긴다).
        ConfirmDialog.Tell(this, "너 같은 녀석이 들어올 장소가 아니다! 꺼지지 못할까!",
                           face: _game.SpeakerFace(building.Code, _cultureNo));
        // 「명성치가 모자랍니다.」(0x00544BA0 · 왕궁 0x00544BF0)는 아래 띠로 간다(0x0040D3B0 → 0x0040E0A0 — 소리 0x1D 가 같이 난다).
        // 0x00580C48 은 화면 맨 아래 31점 높이로 지어지는 띠 창이다(0x0040DF80). 예전에는 [0x00580C6C]&2 를
        // 디버그 깃발로 보고 안 냈는데, 그 칸은 띠 창 자신의 깃발(+0x24)이다.
        (Owner as WorldMapWindow)?.Say(building.Code == PalaceCode ? "명성치가 모자랍니다!" : "명성치가 모자랍니다.");
        _game.Sfx?.Play(SoundBank.BandNoticePart);
        return false;
    }

    /// <summary>
    /// 후원자가 앉은 건물에 들어설 때 도는 <b>설득 애니메이션</b>(MPEFFECT 5번).
    /// </summary>
    /// <remarks>
    /// 원본은 이것을 명성 관문 안에서 돌린다 — <c>0x0044E740</c> 이 후원자의 필요 명성과 내
    /// 명성을 견주고, 그 결과를 그대로 애니메이션의 인자로 넘긴다(우리도 <paramref name="passed"/>
    /// 로 받는다). 그림 넉 장이 곧 결말까지
    /// 담고 있어서, <b>통과면 청을 들어주는 셋째 장에서 멈추고 모자라면 엎어지는 끝 장까지</b>
    /// 간다. 자세한 것은 볼트 <c>22.분석-애니메이션(MPEFFECT·EVANIME)</c> 참고.
    ///
    /// 한 번 만난 뒤에는 원본도 관문을 건너뛴다(후원자 비트 15) — <see cref="PassFameGate"/> 가
    /// 그것을 보므로 이 애니메이션도 <b>첫 알현 때만</b> 돈다.
    /// </remarks>
    public void PlayFameCheck(bool passed) => PlayMpEffect(EffectAnim.Persuade, passed);

    /// <summary>
    /// 자택 "후손을 남긴다" 의 애니메이션 — <b>MPEFFECT 2번(대포)</b>이다.
    /// </summary>
    /// <remarks>
    /// 원본도 그렇다(<c>0x004613E3</c> 이 <c>0x004A6340</c> 을 부른다). 그 껍데기는 인자가
    /// 1 이면 소리 <c>0x2A</c>, 아니면 <c>0x2B</c> 를 함께 낸다 — 되고 안 되고가 곧 소리다.
    /// 장은 0 → 1 → 결말 셋뿐이고 한 장이 하트의 다섯 배 머문다(<c>0x004A5D20</c>, 장 간격 10).
    /// </remarks>
    public void PlayHeir(bool born) => PlayMpEffect(EffectAnim.Cannon, born);

    /// <summary>
    /// 후원자의 마음이 동하는지 — <b>MPEFFECT 3번(하트)</b>이다.
    /// </summary>
    /// <remarks>
    /// 이야기를 고르고 나서 돈다(<c>0x004AE7B7</c> · <c>0x004AE815</c>). 굴림에 이기면
    /// 하트가 커지고, 지면 깨진다 — 넷째 장이 곧 깨진 하트다.
    /// </remarks>
    public void PlayHeart(bool won) => PlayMpEffect(EffectAnim.Heart, won);

    /// <summary>
    /// 굴린 결과대로 MPEFFECT 한 벌을 원본 차례(<see cref="EffectAnim.Frames"/>)와 참으로 돌린다
    /// (<c>0x004A6140(벌, 결과, 소리)</c>).
    /// </summary>
    public void PlayMpEffect(int anim, bool won) =>
        PlayEffect(anim, EffectAnim.Frames(anim, won), EffectPopup.SpanOf(anim), EffectPopup.SoundOf(anim, won));

    // ── 성문 앞 무대 — 배로 닿아 항구에서 마을로 들다 막혔을 때, 성문 장면 대신 이 그림 위에서 돈다 ──

    /// <summary>교섭하는 하트 — 성문 쪽 차례(<see cref="EffectAnim.HeartFrames"/>)와 참(<see cref="GateScene.HeartSpan"/>)이다.</summary>
    void IGateStage.PlayHeart(bool won) =>
        PlayEffect(EffectAnim.Heart, EffectAnim.HeartFrames(won), GateScene.HeartSpan);

    /// <summary>잠입하는 동전(<see cref="EffectAnim.CoinFrames"/>) — 한 걸음에 한 장이라 더 빠르다.</summary>
    void IGateStage.PlayCoin(bool won) =>
        PlayEffect(EffectAnim.Coin, EffectAnim.CoinFrames(won), GateScene.CoinSpan);

    /// <summary>들킨 뒤 달아나는 벌(파트 0) — 갈래 0 의 차례로 돈다.</summary>
    void IGateStage.PlayEscape(bool won) =>
        PlayEffect(EffectAnim.Load, EffectAnim.HeartFrames(won), GateScene.HeartSpan);

    /// <summary>
    /// 동그란 애니메이션 한 벌을 도시 그림 한가운데에서 돌린다.
    /// </summary>
    /// <remarks>
    /// <b>도는 동안 시설 명령 창을 접는다.</b> 명령 창은 제 창(HWND)이라 도시 그림 <b>위에</b>
    /// 뜨는데, 애니메이션은 그림 위에 얹히므로 창에 통째로 가려 안 보였다 — 후원자에게
    /// 이야기를 내밀 때 도는 하트가 그래서 한 번도 안 나왔다. 원본도 이때는 명령 창을 지운다.
    /// </remarks>
    /// <param name="span">한 장이 머무는 참. 안 주면 <see cref="FrameSpan"/> 이다.</param>
    private void PlayEffect(int anim, int[] order, TimeSpan? span = null, int sound = -1)
    {
        if (_playing) return;                       // 도는 동안 또 누르면 겹친다

        var effects = _game.Effects;
        if (effects == null) return;

        bool wasShown = Menus.FacilityWindow is { Visibility: Visibility.Visible };
        if (wasShown) HideMenu(true);

        double side = EffectAnim.Size * _pic;
        var image = new Image { Width = side, Height = side, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(image, GameUi.SpriteScaling);
        RenderOptions.SetEdgeMode(image, EdgeMode.Aliased);
        // 그림 한가운데에 놓는다. 예전에는 누른 건물 위에 놓았는데, 건물이 구석에 있으면
        // 애니메이션도 구석으로 밀려 났다 — 원본은 늘 화면 가운데에서 돈다. 금테는 네 쪽이 같아
        // 틀 한가운데가 곧 그림 한가운데다.
        // <b>파란 막(_shade)보다 위</b>인 틀에 얹는다 — 그림 칸(_layer)에 얹었더니 발견 대본이 막을 덮은 채
        // 굴리는 동전 · 서기 · 대포가 막 밑에 깔려 흐리게 나왔다(베네치아 「지중해의 유혹」, 제보).
        image.HorizontalAlignment = HorizontalAlignment.Center;
        image.VerticalAlignment = VerticalAlignment.Center;
        Panel.SetZIndex(image, 30);
        _frameBox.Children.Add(image);

        // 같은 장이 두 번 나오므로 한 번만 풀어 둔다.
        var art = new BitmapSource?[EffectAnim.FrameCount];

        _playing = true;
        try
        {
            foreach (int f in order)
            {
                if (art[f] == null)
                {
                    var bgra = effects.TryGetBgra(anim, f);
                    if (bgra == null) continue;

                    var bmp = BitmapSource.Create(EffectAnim.Size, EffectAnim.Size, 96, 96,
                                                  PixelFormats.Bgra32, null, bgra, EffectAnim.Size * 4);
                    bmp.Freeze();
                    art[f] = bmp;
                }
                image.Source = art[f];
                // 결말 장으로 넘어가는 참에 소리를 낸다(0x004A5D59 가 깃발을 세우면 0x004A5EB4 가 [+0xC0] 소리를 낸다).
                if (sound >= 0 && f >= Granted) _game.Sfx?.Play(sound);
                Wait(span ?? FrameSpan);
            }
        }
        finally
        {
            _frameBox.Children.Remove(image);
            _playing = false;
            if (wasShown) HideMenu(false);
        }
    }

    /// <summary>결말 장 — 받아 드는 셋째 장과 엎어지는 넷째 장.</summary>
    private const int Granted = 2, Refused = 3;

    /// <summary>
    /// 그동안 화면이 멎지 않게 하면서 한 참 기다린다. 애니메이션을 다 돌리고 나서 명령 창을
    /// 열어야 하는데, <c>Thread.Sleep</c> 으로 막으면 그림이 아예 안 바뀐다.
    /// </summary>
    private static void Wait(TimeSpan span)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(span, DispatcherPriority.Normal,
                                        (_, _) => frame.Continue = false,
                                        Dispatcher.CurrentDispatcher);
        try { Dispatcher.PushFrame(frame); }
        finally { timer.Stop(); }
    }

    /// <summary>
    /// "수련" — 맡은 사람이 먼저 묻고, 창을 닫을 때 아무것도 안 배웠으면 한마디 한다.
    /// </summary>
    /// <remarks>
    /// <b>건물마다 사람도 말도 다르다.</b> 원본은 문구를 <c>0x00490D90(교회, 조합, 그밖)</c>
    /// 으로 고른다 — 건물 종류로 셋 중 하나를 집는 갈래표다(<c>0x00490DDC</c>).
    /// <code>
    ///   0x0055A7E8  교회    "주의 배움의 터전에 잘 오셨습니다. 어떤 학문, 기능을 배우고 싶습니까?"
    ///   0x0055A830  조합    "기술을 습득하고 싶나?"
    ///   0x0055A848  그 밖   "가르쳐 드릴 것은 한가지 밖에 없습니다만."   (배울 것이 하나일 때)
    ///   0x0055A878          "무엇을 배우고 싶은가?"
    /// </code>
    /// 우리가 "수련" 을 내는 곳은 교회와 조합 둘이라 그 둘만 갈랐다.
    /// </remarks>

    /// <summary>항구에 들어설 때의 말 — 부관 물음과 빌린 배 인사(<see cref="HarborMenu.Greet"/>).</summary>
    private void GreetHarbor(bool arrived) => Port.Greet(arrived);

    /// <summary>건물에 들어설 때 그 시설 사람이 건네는 한마디.</summary>
    /// <remarks>
    /// 인사말도 얼굴도 <b>시설이 든다</b> — 원본도 시설 객체마다 제 인사 자리가 있다
    /// (조선소 <c>0x0044B4A0</c>). 도시 창이 하는 일은 어느 시설인지 가르는 것뿐이고,
    /// 시설은 이 창이 든 문화권(<see cref="_cultureNo"/>)으로 제 화자를 찾는다.
    ///
    /// 문구를 아직 못 찾은 시설은 창이 없거나 조용하다.
    /// </remarks>
    private void Greet(Facility facility, CityBuildingTable.Building building, bool arrived = false)
    {
        // 항구·성문의 부관 두 마디(「이 마을에서 잠깐 쉽시다」·「출항할 때에는…」)와 모항 병사는
        // 들어설 때가 아니라 <b>나설 때</b>다 — 칸 10(0x00468790)이 나서기(0x004A2740)에서 돈다.
        // 여기는 칸 2(항구 0x004770A0 · 성문 0x0048F1D0)다. 성문은 들어설 때 아무 말이 없다.

        switch (facility.Kind)
        {
            case FacilityKind.Harbor: GreetHarbor(arrived); break;
            case FacilityKind.Shipyard: Yard.Greet(); break;
            case FacilityKind.Library: Books.Greet(); break;
            case FacilityKind.Tavern: Guests.Greet(); break;
            case FacilityKind.Market: Shop.Greet(); break;
            case FacilityKind.TradingPost: TradePostDialog.Greet(this, _game, _cultureNo); break;
            case FacilityKind.Home: HomeRooms.Greet(); break;

            // 조합(0x004AC840) — 부관이 있으면 부관이, 없으면 조합 사람이 말한다.
            case FacilityKind.Guild:
                if (_game.AideFace is { } trainer)
                    TalkDialog.Say(this, trainer, "", "제독, 조합에 무슨 일이십니까?");
                else
                    ConfirmDialog.Tell(this, "훌륭한 선원이 되고 싶다면 여기서 수행하고 가게.",
                                       face: _game.SpeakerFace(building.Code, _cultureNo));
                break;
        }

        MeetFamily(facility, building);
    }

    /// <summary>
    /// 모항의 시설에서 아내·아이와 마주친다(<c>0x004A1EB0</c>).
    /// </summary>
    /// <remarks>
    /// 원본은 인사 다음, <b>후원자가 앉아 있지 않을 때만</b> 이 자리를 본다 — 왕궁에 후원자가
    /// 앉은 날에는 가족 대사 여섯 줄이 안 나온다. 규칙과 문구는 <see cref="FamilyVisit"/> 에 있다.
    /// </remarks>
    private void MeetFamily(Facility facility, CityBuildingTable.Building building)
    {
        // 말하는 시설은 다섯뿐이다. 그 밖은 vtbl+0x10 이 기본 구현이라 아무 일도 안 난다.
        if (facility.Kind is not (FacilityKind.TradingPost or FacilityKind.Inn
                                  or FacilityKind.Shipyard or FacilityKind.Palace
                                  or FacilityKind.Market)) return;

        // 후원자가 앉은 건물이면 그쪽이 먼저다(slot7 이 1 을 돌려주면 slot8 이 아예 안 불린다).
        if (building.Kind is { Length: > 0 } kind && PatronAt(building.Code, kind) != null) return;

        if (!FamilyVisit.Due(_player, _cityId, _game.Random)) return;
        if (FamilyVisit.MetChild(_player, _game.Random) is not { } child) return;

        var face = _game.Faces?.TryGetBgra(Home.FaceOf(child, child.AgeOn(_player.Date)),
                                           child.Daughter);
        bool girl = child.Daughter;
        var dice = _game.Random;

        // 시장만 아내가 먼저 말을 걸고 아이가 받는다 — 아내가 없으면 한 줄도 안 나온다.
        if (facility.Kind == FacilityKind.Market)
        {
            if (_player.Spouse.Length == 0) return;
            var (wife, said) = FamilyVisit.MarketWords(girl, dice);
            TalkDialog.Say(this, WifeFace(), "", wife);
            TalkDialog.Say(this, face, child.Name, said);
            return;
        }

        TalkDialog.Say(this, face, child.Name, facility.Kind switch
        {
            FacilityKind.TradingPost => FamilyVisit.TradePostWord(girl, dice),
            FacilityKind.Inn => FamilyVisit.InnWord(girl, dice),
            FacilityKind.Shipyard => FamilyVisit.ShipyardWord(girl, dice),
            _ => FamilyVisit.PalaceWord(girl, dice),
        });
    }

    /// <summary>지금 떠 있는 건물 사진. 명령 창을 닫으면 같이 걷는다.</summary>
    private BuildingPhotoWindow? _photoWindow;

    /// <summary>
    /// 게임 640x480 화면에서 타원 사진이 앉는 자리. 도시 그림은 (0,0)~(400,320) 이고
    /// 사진은 (320,240) 부터라 <b>오른쪽 아래 모서리만</b> 겹친다.
    /// </summary>
    private const int PhotoLeft = 320, PhotoTop = 240;

    /// <summary>
    /// 그 건물의 타원 사진을 오른쪽 아래에 띄운다(<see cref="BuildingPhoto"/>).
    /// 술집·여관이면 사진 앞에 손님도 세운다. 사진을 못 구하면 조용히 넘어간다 —
    /// 사진은 덤이고 명령 창은 이미 열린다.
    /// </summary>
    private void ShowPhoto(FacilityKind kind, int buildingCode)
    {
        _photoWindow?.Close();
        _photoWindow = null;
        _photoOf = (kind, buildingCode);

        var photos = _game.Photos;
        if (photos == null) return;

        int k = photos.Pick(_culture, buildingCode);
        if (k < 0) return;

        var people = kind == FacilityKind.Home ? WifeArt() : Guests.GuestArt(kind);
        // 도시마다 갈아 끼운 사진이 먼저다(한양 왕궁 — asset/buildingphoto).
        var art = photos.TryGetCityBgra(_cityId, buildingCode) ?? photos.TryGetBgra(k);
        _photoWindow = BuildingPhotoWindow.Show(this, art, people, _scale,
                                                new Point(Left + (PhotoLeft + _frameBorder) * _pic,
                                                          Top + (PhotoTop + _frameBorder) * _pic));
    }

    /// <summary>
    /// 사진을 잠깐 걷고 그 자리(화면 좌표)를 준다 — 조선소의 배 그림 창이 거기 앉는다
    /// (원본도 <c>0x004A21C0</c> 로 사진을 걷고 <c>0x00494900</c> 으로 배 그림을 세운다).
    /// </summary>
    internal Point StashPhoto()
    {
        _photoWindow?.Hide();
        return new Point(Left + (PhotoLeft + _frameBorder) * _pic, Top + (PhotoTop + _frameBorder) * _pic);
    }

    /// <summary>걷어 둔 사진을 되살린다(<c>0x004A2180</c>).</summary>
    internal void UnstashPhoto() => _photoWindow?.Show();

    /// <summary>지금 뜬 사진이 어느 건물 것인지 — 손님을 다시 세울 때 쓴다.</summary>
    private (FacilityKind Kind, int Code)? _photoOf;

    /// <summary>
    /// 사진 앞 손님을 다시 세운다 — 부하로 들인 사람은 술집에 남지 않는다.
    /// </summary>
    /// <remarks>
    /// 손님 그림을 누른 그 처리 안에서 불리므로 창을 바로 부수지 않고 한 박자 미룬다.
    /// </remarks>
    internal void RefreshPhoto()
    {
        if (_photoWindow == null || _photoOf is not { } of) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (_photoWindow != null) ShowPhoto(of.Kind, of.Code);
        });
    }

    /// <summary>
    /// 자택 사진 앞에 세우는 <b>아내</b>. 아내가 없거나 얼굴을 못 읽으면 빈 목록이다.
    /// </summary>
    /// <remarks>
    /// 원본도 자택 인물 목록에는 <b>아내 하나</b>만 넣고(<c>0x004A19D0</c> 이 건물 11 일 때만),
    /// 아이는 아예 못 누른다. 눌렀을 때 도는 것은 <c>0x00414AD0</c> → <c>0x004149F0</c> 이다.
    /// </remarks>
    private IReadOnlyList<BuildingPhotoWindow.GuestArt> WifeArt()
    {
        if (_player.Spouse.Length == 0) return [];
        if (_game.Barmaids?.Find(_player.SpouseId) is not { } her) return [];

        // 술집 손님처럼 <b>작은 전신 그림</b>으로 선다 — 그 여급이 제 마을 술집에 서던 그림 그대로다
        // (그 마을 문화권 여자 가운데 마을 · 여급 번호로 고른 한 장, TavernGuests.MaidArt). 그림을 못 읽으면 얼굴로 물러선다.
        // 개발 창 「여급」 탭에서 씌운 전신 그림이 먼저다(요청 — 버그 리포트 #86).
        if ((_game.Guests?.ArtOrCustom(BarmaidTable.BodyOf(her), female: true)
             ?? _game.Guests?.MaidArt(_game.CultureOf(her.City), TavernGuests.MaidSeed(her.City, her.Id))) is { } art
            && _game.Guests.TryGetBgra(art) is { } body)
            return [new(body, art.Width, art.Height, _player.Spouse, TalkToWife)];

        if (_game.Faces?.TryGetBgra(her.Face, female: true) is not { } bgra) return [];
        return [new(bgra, PortraitW, PortraitH, _player.Spouse, TalkToWife)];
    }

    /// <summary>아내 얼굴 — 그 여급의 얼굴(FEMALE.CDS). 없으면 null.</summary>
    private uint[]? WifeFace() =>
        _game.Barmaids?.Find(_player.SpouseId) is { } her ? _game.Faces?.TryGetBgra(her.Face, female: true)
        : _player.Spouse.Length > 0 ? _game.Faces?.TryGetBgra(Local.Helpers.Portraits.NamedWifeFace, female: true)
        : null;

    /// <summary>초상화 크기(FEMALE.CDS 한 장).</summary>
    private const int PortraitW = 80, PortraitH = 96;

    /// <summary>
    /// 아내에게 말을 건다(<c>0x004149F0</c>).
    /// </summary>
    /// <remarks>
    /// 아이가 하나라도 있으면 <b>아내 한 줄 · 아이 한 줄</b>이고, 없으면 아내 혼잣말 한 줄이다.
    /// 끼는 아이와 대본은 <see cref="Home.TalkerOf"/> · <see cref="Home.TalkWith"/> 에 있다.
    /// </remarks>
    private void TalkToWife()
    {
        var dice = _game.Random;
        var face = _game.Barmaids?.Find(_player.SpouseId) is { } her
            ? _game.Faces?.TryGetBgra(her.Face, female: true) : null;

        if (Home.TalkerOf(_player, dice) is not { } child)
        {
            TalkDialog.Say(this, face, "",
                           Home.WifeAlone[dice.Next(Home.WifeAlone.Length)]);
            return;
        }

        int age = child.AgeOn(_player.Date);
        var talk = Home.TalkWith(child.Daughter, age, dice);
        // 「%s%s 크면」의 조사는 은/는이다(0x004147F7 의 0x004281B0(이름, 1)).
        TalkDialog.Say(this, face, "",
                       string.Format(talk.Wife, child.Name, GameUi.Josa(child.Name, "은", "는")));
        // 네 살까지는 아기 대본(「아~, 아~.」)인데, 원본 얼굴 표(0x00560D10)의 첫 칸은 딸이 139 · 140 이라
        // 열 살 넘어 보이는 소녀 그림이 떴다(버그 리포트 #23 — 원본 0x004149F0 → 0x00469540 도 같은 얼굴이다).
        // 소개 때 쓰는 아기 그림(EVSTILL 8, 0x0045FFE6)을 걸어 나이에 맞춘다 — 원본과 다르게 했다.
        if (age < Home.BabyTo)
            DiscoveryDialog.Show(this, _game.EventStills, Home.BabyStill, talk.Child, title: child.Name);
        else
            TalkDialog.Say(this, _game.Faces?.TryGetBgra(Home.FaceOf(child, age), child.Daughter),
                           child.Name, talk.Child);
    }

    /// <summary>
    /// 건물 <b>위에</b> 이름표를 띄운다. 원본은 밑에 붙이는데, 우리 커서는 이름표를 덮고
    /// 앉아 글자가 가린다 — 커서가 누르는 자리는 늘 이름표 아래가 되게 위로 올렸다.
    /// 그림 꼭대기에 붙은 건물이라 위로 넘칠 때만 밑으로 돌린다.
    /// </summary>
    private void ShowTag(Border tag, Rect area, double scale)
    {
        tag.Visibility = Visibility.Visible;
        tag.UpdateLayout();
        double w = tag.ActualWidth > 0 ? tag.ActualWidth : 52;
        double h = tag.ActualHeight > 0 ? tag.ActualHeight : GameUi.BandRows;
        double x = (area.X + area.Width / 2) * scale - w / 2;
        Canvas.SetLeft(tag, Math.Clamp(x, 0, Math.Max(0, CityPictures.Width * scale - w)));

        // 원본은 이름표를 건물 <b>아래</b>에 붙인다. 그림 밑단을 넘칠 때만 위로 올린다.
        double below = (area.Y + area.Height) * scale + 2;
        double bottom = CityPictures.Height * scale;
        Canvas.SetTop(tag, below + h <= bottom ? below : Math.Max(0, area.Y * scale - h - 2));
    }

    /// <summary>
    /// 이 화면이 띄우는 창 둘 — 시설 명령 창과 도시 커맨드 창.
    /// </summary>
    /// <remarks>
    /// 창을 언제 어디에 내고 닫을 때 무엇을 되돌리는지는 <see cref="CityMenus"/> 가 든다.
    /// 여기서는 그때 되돌릴 것(사진 · 곡 · 이름표)만 일러 준다.
    /// </remarks>
    private CityMenus Menus => _menus ??= new CityMenus(this,
        onFacilityOpening: () =>
        {
            foreach (var tag in _tags) tag.Visibility = Visibility.Collapsed;
        },
        onFacilityClosed: () =>
        {
            _photoWindow?.Close();
            _photoWindow = null;
            _bgm?.Play(_cityTrack);
            _guests?.Left();
            // 시설에서 함대 · 부하가 바뀌었을 수 있다(항구 함대편성, 술집 부하 들이기 따위) — 나설 때 쪽지를 고쳐 쓴다.
            RefreshShipLabel();
            _skillNote?.Refresh(_game);

            // 이번에 든 후원자 건물에서 계약을 맺었으면 나설 때 「후원자 건물 나섬」(갈래 5)을 올린다 — 원본의
            // 나서기(0x0044E6C0)는 나가기 줄 · ESC · 설득 끝 어느 길로 나서든 돌고, [+0xC0](계약을 맺음, 0x004AF3C9)이
            // 서 있을 때만 0x004AB640 을 부른다(0x0044E721).
            if (_patronMenu is { SignedHere: true } signed)
            {
                signed.SignedHere = false;
                RunStory(Engine.Disev.DisevEvent.LeaveSponsor(_pickedCode));
            }

            // 항구·성문을 마지막 줄(ESC 도 같다)로 나서 마을에 들면 부관이 한마디 한다 — 출항·탐험은
            // 그 줄에서 먼저 지워 여기 안 온다.
            if (_gateway is { } kind)
            {
                bool arrived = _arrived;
                _gateway = null;
                _arrived = false;
                LeaveGateway(kind, arrived);
            }
        });

    private CityMenus? _menus;

    /// <summary>시설 명령 창. 줄에 손을 달아 주는 곳들이 이것을 쓴다.</summary>
    private GameMenuHost Menu => Menus.Facility;

    /// <summary>
    /// 명령 창을 연다. 건물마다 도는 곡이 다르면 <paramref name="track"/> 으로 준다 —
    /// 안 주면 도시 곡으로 돌아간다(다른 건물로 옮겨 갈 때 술집 곡이 따라오지 않게).
    /// </summary>
    private void ShowMenu(Func<GameMenu> build, int? track = null)
    {
        if (Gone) return;   // 들어설 때의 인사가 떠 있는 채로 출항했다 — 바다 위에 시설 명령 창을 띄우지 않는다
        Menus.ShowFacility(build);
        _bgm?.Play(track ?? _cityTrack);
    }

    /// <summary>명령 창을 닫고 도시로 돌아간다 — 곡도 도시 것으로 되돌린다.</summary>
    private void CloseMenu() => Menus.CloseFacility();

    /// <summary>
    /// 시설에서 "기능" 을 골랐을 때 뜨는 창. 제목이 없고 줄만 넷이다 —
    /// 저장·로드·게임 종료·게임 재개를 <see cref="GameSystemMenu"/> 가 든다.
    /// </summary>
    /// <summary>
    /// 자택·여관의 "기능" 줄 — 저장·로드·게임 종료다. 도시 일이 아니라 판 일이라
    /// <see cref="GameSystemMenu"/> 가 든다.
    /// </summary>
    private GameMenu SystemMenu() => GameSystemMenu.Build(this, _game, Menu);

    /// <summary>
    /// 도시 커맨드 창 — 줄 차례와 이름은 <see cref="CityCommandMenu"/> 가 든다.
    /// 여기서는 줄마다 할 일만 채워 준다.
    /// </summary>
    private GameMenu CityMenu(string cityName) =>
        CityCommandMenu.Build(cityName, new CityCommandMenu.Actions(
            EnterMapPoint: EnterMapPoint,
            ShowPerson: ShowPerson,
            ShowFleet: _player.Ships.Count > 0 ? ShowFleet : null,
            ShowBelongings: ShowBelongings,
            ShowCityInfo: ShowCityInfo,
            ShowHints: ShowHints,
            ShowContract: ShowContract,
            ShowPatrons: () => KeepCityMenu(Patrons.ShowPatrons),
            ShowMap: () => _cityMenu.Push(MapMenu),
            Quit: () => GameSystemMenu.Quit(this, _game, Menu, _cityMenu),
            Cancel: CloseCityMenu,
            ShowNobility: Engine.Town.Nobility.Enabled
                ? () => KeepCityMenu(() => PersonInfoDialog.ShowNobility(this, _game))
                : null,
            // 바다 「정보」와 같은 발견물 지도 — 지도 창이 연다(단축키 D 와 같은 길).
            ShowDiscoveryMap: Local.Settings.GameSettings.ShowDiscoveryMapMenu && Owner is WorldMapWindow
                ? () => KeepCityMenu(() => (Owner as WorldMapWindow)?.MapByKey())
                : null));

    /// <summary>
    /// 인물 정보. <b>부하가 하나라도 있으면</b> 원본처럼 누구를 볼지 먼저 묻고,
    /// 아무도 없으면 곧바로 제독의 판을 낸다.
    /// </summary>
    private void ShowPerson() => PersonInfoMenu.Show(this, _game, _cityMenu);

    /// <summary>화면 밖 시험(<c>CDS_DIALOG=fleetsave</c>).</summary>
    internal void ShowFleetForTest() => ShowFleet();

    /// <summary>함대 정보 판. 함대좌표는 육분의가 있으면 도시 안에서도 적는다 — 원본도 도시인지는 안 따진다.</summary>
    private void ShowFleet() => KeepCityMenu(() => FleetInfoDialog.Show(this, _player, WorldMapWindow.Current?.CoordLine() ?? "", items: _game.Items,
                                                                    cargoName: c => GameInfo.CargoLabel(_game, c),
                                                                    cargoInfo: (w, c) => GoodsInfoDialog.Show(w, _game, c.Kind, c.Shelf), game: _game));

    /// <summary>
    /// 정보 판 하나를 띄우는 동안 도시 커맨드 창을 감춰 두었다가 <b>도로 편다</b> — 원본은 판을 닫으면 차림표를
    /// 다시 낸다(<c>0x004934A3</c> 가 <c>0x110</c> 을 적어 <c>0x00492FE7</c> 로 되돌아간다). 창이 닫히는 것은
    /// 취소 · 맵 포인트 · 게임 종료뿐이다.
    /// </summary>
    private void KeepCityMenu(Action show)
    {
        var menu = _cityMenu.Window;
        GameWindow.TrySetVisibility(menu, Visibility.Hidden);
        try { show(); }
        finally
        {
            // 판을 보는 사이 명령 창이 닫혔거나 닫히는 중이면 펴지 않는다.
            if (menu is { IsLoaded: true } && GameWindow.TrySetVisibility(menu, Visibility.Visible)) menu.Activate();
        }
    }

    /// <summary>
    /// 「맵 포인트에 들어간다」 — 이 도시의 건물을 늘어놓고 고른 데로 들어간다.
    /// </summary>
    /// <remarks>
    /// 게임 커맨드의 그 줄이다(<c>0x0053BE10</c>). 누르면 <b>"어디로 들어 가시겠습니까?"</b>
    /// (<c>0x0053BF38</c>) 창이 뜨고 그 도시의 건물이 줄줄이 선다 — 고르면 그 건물의 명령
    /// 창이 열린다. 그림에서 작은 건물을 눈으로 찾아 누르지 않아도 되는 길이다.
    /// 건물이 하나도 없으면 <b>빈 목록</b>이다 — 「맵 포인트 데이터가 없습니다」(<c>0x0053A7FB</c>)를 내는
    /// 자리는 EXE 안에 없다.
    /// </remarks>
    private void EnterMapPoint()
    {
        var spots = Standing(_cityId);

        // 줄은 건물 이름이다 — "베렌의 탑" 처럼 그 도시만의 이름이 뜨고, 없으면 종류를 낸다.
        int at = MapPointDialog.Ask(this,
            [.. spots.Select(b => b.Name.Length > 0 ? b.Name : b.Kind)]);
        if (at < 0 || at >= spots.Count) return;

        CloseCityMenu();
        Enter(spots[at]);
    }

    /// <summary>「지도를 본다」 한 겹 — 항해지도 · 취소(<c>0x0049328E</c>).</summary>
    private GameMenu MapMenu() => CityCommandMenu.Map(
        wide: LookAtChart,
        back: _cityMenu.Pop);

    /// <summary>
    /// 항해지도 창을 띄운다 — 바다와 <b>같은</b> 모달 창이다. 창을 그리는 것은 함대 창이 맡는다.
    /// </summary>
    /// <remarks>
    /// 창이 떠 있는 동안 커맨드 창은 감춰 두고, 닫으면 「지도를 본다」 한 겹을 도로 낸다
    /// (<c>0x0049334C</c> 가 취소가 아니면 메뉴를 다시 띄운다).
    /// </remarks>
    private void LookAtChart()
    {
        if (Owner is not WorldMapWindow map) { CloseCityMenu(); return; }
        map.ShowSeaChart(this, _cityMenu.Window);
    }

    /// <summary>도시 정보 창을 낸다. 표를 못 읽어도 열린다 — 그 줄만 비는 채로 뜬다.</summary>
    private void ShowCityInfo() => KeepCityMenu(() =>
    {
        // 도시정보를 보면 딸린 내륙 도시(호르무즈 ← 사마르칸트 따위)를 알게 된다(요청) — 세계지도에 뜨고
        // 그 특산품도 이 항구에 들어온다. 원본은 항해 중 시야(0x0048D98F)로만 알았다.
        if (TradeRules is { } rules)
            foreach (int inland in rules.InlandOf(_cityId))
                if (_game.CityStanding(inland)) _player.Know(inland);
        CityInfoDialog.Show(this, _cityName, _cityId, _game.CityRows,
                            _game.Nations, _game.Goods, _game.ItemPictures,
                            Market?.Rates ?? _game.Rates,
                            TradeRules?.ShownSpecials(_player, _cityId));
    });

    /// <summary>
    /// 여관에 묵는다. 게임 차례 그대로 — 값을 부르고, YES 면 그때서야 돈을 본다.
    /// </summary>
    /// <remarks>
    /// 묵고 나면 한 달이 가므로 상단 띠의 날짜가 그만큼 넘어간다.
    /// </remarks>
    private void Stay()
    {
        var inn = _lodging ??= new Lodging(_game.CityRows, _game.Rates);
        int price = inn.PriceAt(_cityId);

        // 여관 주인이 얼굴을 띄우고 묻는다(0x0047FC5B — 시설 +0x80).
        // 여관 창이 떠 있으면 그 위에 얹는다 — 도시 화면에 얹으면 여관 창과 형제가 되어, 쥐가 여관 창 단추에
        // 오르는 순간(초점이 옮겨 가) 여관 창이 알림 위로 올라온다.
        var owner = Menu.Window ?? this;
        if (!ConfirmDialog.Ask(owner, $"선불이네. 우리 집은 한 달에 금화 {price}닢인데, 머물고 갈텐가?",
                               face: _game.SpeakerFace(InnCode, _cultureNo)))
            return;

        if (!_player.CanAfford(price))
        {
            NoticeDialog.Show(owner, "소지금이 모자랍니다");
            return;
        }

        // 차례는 원본 그대로다(0x0047FC78~): 화면을 덮고 값을 치르고 서른 날을 보낸 뒤 밝히고,
        // 말을 조금 배우고(0x0047FAE0), 모항이면 능력이 오를 때가 있고(0x0047FB80), 일어난 말, HP 다.
        DayPass.Blackout(this, () => inn.Stay(_player, _cityId));
        _player.Note(Player.TraceInnStay);   // 0x0047FCA8 — 행적에 숙박을 적는다
        TellTongue(inn.LearnTongue(_player, _cityId, _game.Nations, _random, won => PlayMpEffect(EffectAnim.Scribe, won)));
        HomeInnBonus();
        NoticeDialog.Show(owner, Lodging.WakeWord(_random));
        // 한 달 묵으면 HP 가 30~59 찬다(0x0047FCFF).
        _player.SetCondition(_player.Condition + Vitality.InnRest(_random));
    }

    /// <summary>
    /// 모항 여관에 묵으면 가끔 능력이 오른다(<c>0x0047FB80</c>) — <c>rand(100) &lt;= 5</c> 일 때 체력·지력·무력·매력·운
    /// 가운데 <c>rand(5)</c> 로 하나를 1 올린다(<c>0x00432C50</c>, 100 에서 자름). 알리는 말은 없다.
    /// </summary>
    private void HomeInnBonus()
    {
        if (_cityId != _player.HomePort || _random.Next(100) > 5) return;
        int which = _random.Next(5);
        if (_player.Abilities[which] < Ability.Max) _player.AdjustAbility(which, 1);
    }

    private Lodging? _lodging;

    /// <summary>셋 중 하나를 고르는 데 쓴다. 원본도 rand(3) 으로 고른다.</summary>
    private readonly Random _random = new();

    /// <summary>
    /// 여관 「허드렛일」(<c>0x0047FD60</c>) — 주머니가 가벼울 때만 나오는 줄이다.
    /// </summary>
    /// <remarks>
    /// YES 면 <b>한 해</b>가 통째로 가고(피로가 다 풀리고 규율이 가득 찬다) 컨디션이 10~19 차며,
    /// 그 고장 말을 배울 수도 있다(<see cref="Lodging.LearnTongue"/>). 삯은 시세를 먹인 1200 닢이다.
    /// 원본은 <b>삯을 알리고 나서</b> 돈을 넣는데, 셈이 같으니 여기서는 알림 뒤에 넣는다.
    /// NO 면 아무 말 없이 끝난다.
    /// </remarks>
    private void OddJob()
    {
        var inn = _lodging ??= new Lodging(_game.CityRows, _game.Rates);
        var face = _game.SpeakerFace(InnCode, _cultureNo);
        if (!ConfirmDialog.Ask(Menu.Window ?? this, Lodging.OddJobAsk, face: face)) return;

        int pay = inn.OddJobPay(_cityId);
        // 일하는 한 해 동안은 여관 창을 접는다 — 접지 않으면 어둠이 걷힌 뒤 여관 창이 다시 앞에 서서 주인의 말과
        // 삯 알림을 덮었다. 화면이 까매졌다 밝으며 한 해가 간 것을 먼저 보이고, 말을 다 듣고 나서 여관 창을 다시 낸다.
        bool wasShown = Menus.FacilityWindow is { Visibility: Visibility.Visible };
        if (wasShown) HideMenu(true);
        try
        {
            // 한 해가 가는 동안 화면이 덮였다 밝는다(0x004A5AE0(0x14, 1)).
            DayPass.Blackout(this, () => _player.PassTownDays(Lodging.OddJobDays));
            _player.SetCondition(_player.Condition + Lodging.OddJobRest(_random));
            TellTongue(inn.LearnTongue(_player, _cityId, _game.Nations, _random, won => PlayMpEffect(EffectAnim.Scribe, won)));

            ConfirmDialog.Tell(this, Lodging.OddJobDone, face: face);
            NoticeDialog.Show(this, $"금화 {pay}닢을 손에 넣었다!");
            _player.Earn(pay);
        }
        finally
        {
            if (wasShown) HideMenu(false);
        }
    }

    /// <summary>여관 건물 코드(화자표) — 주인은 여자다.</summary>
    private const int InnCode = 5;

    /// <summary>말을 한 조각 배웠으면 알린다(<c>0x005443B8</c>).</summary>
    private void TellTongue(string? tongue)
    {
        if (tongue is { Length: > 0 })
            NoticeDialog.Show(Menu.Window ?? this, $"{tongue}{GameUi.Josa(tongue, "을", "를")} 조금 습득했다!");
    }

    /// <summary>
    /// 교역소 「회화」(<c>0x00481A10</c>) — 도시 상태로 비싸게 팔리는 것이 있으면 금화 1닢에 일러 주고,
    /// 없으면 그 도시 특산품을 자랑한다.
    /// </summary>
    /// <remarks>
    /// 특산품 자랑은 (도시 번호 + (해-1480)/8) 을 씨로 네 갈래 중 하나다(노예면 늘 권하는 말). 재고가 있는지로
    /// 말끝이 갈린다. 넷째 갈래의 둘째 이름은 원본이 「리스본산와인」을 만든 버퍼를 곧바로 교역품 이름으로
    /// 덮어써서(<c>0x0042E310</c> 이 한 버퍼를 쓴다) 결국 교역품 이름만 나온다 — 그대로 옮겼다.
    /// </remarks>
    private void TradeTalk()
    {
        if (TradeRules is not { } rules || _game.Goods is not { } goods) return;
        var owner = Menu.Window ?? this;
        var face = _game.SpeakerFace(TradePostDialog.TradingPostCode, _cultureNo);
        void Say(string text) => ConfirmDialog.Tell(owner, text, face: face);

        if (rules.TipOf(_player, _cityId, _random) is { } tip)
        {
            if (!ConfirmDialog.Ask(owner, "나리, 돈벌이 이야기가 있는데, 금화 1닢으로 어떠신가?", face: face))
            {
                Say("듣고 싶지 않다면 그만두게나.");
                return;
            }
            if (_player.Gold < 1)
            {
                Say("응? 빈털터리인가?");
                return;
            }
            Say($"지금, 이 마을에서는 {tip.Name}{NameToken.Of(tip.Name, 0)} 비싸게 팔리네.");
            _player.SetGold(_player.Gold - 1);
            return;
        }

        int special = rules.SpecialOf(_player, _cityId);
        if (goods.Find(special) is not { } item)
        {
            Say("지금은 아무 흥미있는 이야기거리가 없네.");
            return;
        }

        bool stocked = rules.StockOf(_player, _cityId)[TradePost.SpecialCell] > 0;
        string g = item.Name, city = _cityName;
        string recommend = $"으-음, 그렇군. 우리집에서 취급하고 있는 것 중에는, {g}{NameToken.Of(g, 2)} "
                           + (stocked ? "권하고 싶네." : "권하고 싶네마는.");
        if (g == "노예")
        {
            Say(recommend);
            return;
        }

        Say(TradePost.BoastKind(_cityId, _player.Date.Year) switch
        {
            0 => $"{city}{NameToken.Of(city, 9)} {g}의 " + (stocked ? "본산지라네. 다른 것에 비할 수 없네." : "본산지네. 빨리 사 놓고 또 오게나."),
            1 => $"{city}에 와서 {g}{NameToken.Of(g, 2)} " + (stocked ? "사지 않으면 손해보네." : "사야지! 지금은 품절이지만."),
            2 => recommend,
            _ => $"우리집에서 취급하고 있는 {g}{NameToken.Of(g, 1)} 다른 것에 뒤지지 않네. {g}"
                 + (stocked ? $"{NameToken.Of(g, 1)} 최고지." : $"{NameToken.Of(g, 2)} 원한다면 다음에 들여올 때까지 기다리게."),
        });
    }

    /// <summary>
    /// 소지품 정보 창을 낸다. 아이템 표를 못 읽어도 열린다 — 이름이 번호로 나올 뿐이다.
    /// </summary>
    private void ShowBelongings() => KeepCityMenu(() =>
        BelongingsDialog.Show(this, _player, _game.Items, _game.ItemText, _game.ItemPictures,
                              GameInfo.DiscoveryNames(_game), _game));

    /// <summary>
    /// 계약 정보 창을 낸다. 계약이 없으면 빈 판이 뜬다.
    /// </summary>
    /// <remarks>
    /// 증거품은 계약 중 발견한 것이 준 물건 가운데 <b>아직 지니고 있는</b> 것만 센다 —
    /// 팔아 버렸으면 내밀 증거가 없다. 판에 채울 것은 <see cref="GameInfo.ContractSheetOf"/>
    /// 가 짓는다(지도 창과 한 벌이다).
    /// </remarks>
    private void ShowContract() => KeepCityMenu(() =>
    {
        // 계약이 없으면 얼굴 없는 상자로 물린다(0x00493266 → 0x0053BF58).
        var sheet = GameInfo.ContractSheetOf(_game);
        if (sheet.Contract == null)
        {
            NoticeDialog.Show(this, "계약을 맺지 않았습니다");
            return;
        }
        ContractDialog.Show(this, sheet.Contract, _player.Date,
                            sheet.HintName, sheet.Found, sheet.Evidence,
                            _game.Sponsors?.FindByName(sheet.Contract?.Sponsor ?? "")?.Name);
    });

    /// <summary>힌트 이름. 판이 게임 표 · DB · 번호 차례로 물러서며 찾아 준다.</summary>
    private string HintNameOf(int id) => _game.HintName(id);

    /// <summary>얻은 힌트를 늘어놓는다. 이름은 판이 찾아 준다.</summary>
    /// <remarks>
    /// 다른 정보 판처럼 보는 동안 커맨드 창을 감춰 둔다(<see cref="KeepCityMenu"/>). 그래서 판의 주인은
    /// 커맨드 창이 아니라 도시 화면이다 — 감춘 창을 주인으로 삼지 않는다.
    /// </remarks>
    private void ShowHints() => KeepCityMenu(ShowHintsBody);

    private void ShowHintsBody()
    {
        // 원본은 그냥 늘어놓기만 하지 않는다 — 한 줄을 고르고 결정하면 그 이야기를 편다.
        //
        // 보고까지 마친 힌트는 여기서 빠진다(원본 힌트 상태 15). 발견만 해서는 안 빠지는
        // 것이 옳다 — 까닭은 DiscoveryLog.IsHintDone 에 적어 두었다.
        Window owner = this;
        var ids = _game.Discoveries?.LiveHints(_player) ?? [.. _player.Hints.Order()];

        // 모드 「향상된 힌트 보기」 — 목록과 설명을 한 창에 나란히.
        if (HintBrowserDialog.IsOn(_player)) { HintBrowserDialog.Show(owner, _game, ids); return; }

        while (true)
        {
            // 힌트가 없으면 원본도 설득 때와 같은 「설득 가능한 힌트가 없습니다」를 낸다.
            // 정보 제공 등급 「상세」면 이름 아래에 그 힌트가 가리키는 발견물을 단다.
            int at = ListPickDialog.Pick(owner, [.. ids.Select(HintNameOf)],
                                         subtitles: [.. ids.Select(_game.HintDiscoveryNames)],
                                         rightTexts: [.. ids.Select(id => _game.Hints?.Find(id) is { } hint
                                             ? _game.Hints.CategoryOf(hint.Category) : "")]);
            if (at < 0 || at >= ids.Count) return;
            if (_game.Hints?.Find(ids[at]) is not { } hint) return;

            HintDetailDialog.Show(owner, hint, _game.Hints.CategoryOf(hint.Category),
                                  _player.Fame, _game.MateSpeaks, _player.Contract?.Hint == hint.Id);
        }
    }

    /// <summary>계약 힌트·기능·언어 쪽지를 설정대로 붙이거나 걷는다.</summary>
    private void SyncSkillNote()
    {
        if (!IsLoaded) return;
        if (GameSettings.ShowSkillOverlay || GameSettings.ShowContractHintOverlay)
        {
            if (_skillNote == null)
                _skillNote = SkillOverlayWindow.Attach(this, _game, _noteFontSize);
            else
                _skillNote.Refresh(_game);
        }
        else
        {
            _skillNote?.Close();
            _skillNote = null;
        }
    }

    /// <summary>
    /// 함대 쪽지를 지금 함대로 채운다 — 배마다 한 줄 「배 이름(선체)」, 함대 차례대로.
    /// 배가 없으면 쪽지가 안 뜬다.
    /// </summary>
    private void RefreshShipLabel()
    {
        _shipNote?.Set(GameSettings.ShowFleetOverlay
            ? string.Join(Environment.NewLine,
                ["현재 함대", .. _player.Ships.Select(s => $"{s.Name}({s.Hull.Name})")])
            : "");
        _hintNote?.Set(GameSettings.ShowHintOverlay
            ? string.Join(Environment.NewLine, ["현재 힌트", .. GameInfo.HintNames(_game)])
            : "");
        // 발견물 수 — 찾은 것 / 발견물 표 전체. 들어낸 노예와, 모조품 · 인물 · 사건 · 비보처럼 발견물 표를 빌린 줄은
        // 안 센다(DiscoveryTable.CountedTotal) — 예전에는 그것까지 넣어 273 이었다.
        // 꺼 두었으면 안 센다 — 창이 앞에 올 때마다 불리는데 표를 통째로 훑어 버벅거렸다(제보).
        if (!GameSettings.ShowDiscoveryCount) { _foundNote?.Set(""); return; }
        var table = _game.Discoveries?.Table;
        int total = table?.CountedTotal ?? 0;
        int found = table?.CountedFound(_player.Discoveries) ?? _player.Discoveries.Distinct().Count();
        _foundNote?.Set(total > 0 ? $"발견물 {found} / {total}" : $"발견물 {found}");
    }

    /// <summary>
    /// 시설의 명령 창을 짓는다 — 줄과 손은 <see cref="TownMenu"/> 가 짝지어 주고,
    /// 여기서는 <b>이 도시의 형편</b>만 채워 준다.
    /// </summary>
    private GameMenu BuildMenu(Facility facility, string title, int code, uint teachMask,
                               string kind)
    {
        var patron = PatronAt(code, kind);
        var state = TownStateOf(facility, code, teachMask, patron);
        // 내밀 힌트가 없어 후원자 줄이 빠질 자리 — 딴 일도 하는 건물이면 「설득」을 흐리게 남긴다(요청).
        if (patron != null && Patrons.NoHintTip(patron) != null && HasOtherWork(facility, state))
            state = state with { PatronRow = Facility.Persuade, PatronDim = true };

        var menu = TownMenu.Build(facility, title, code, teachMask, patron, state, this);
        // 줄 끝을 넘으면 사진 속 사람들로 이어진다 — 줄과 사람이 한 고리다(0x004A2320).
        menu.Ring = () => _photoWindow;
        return menu;
    }

    /// <summary>후원자 줄과 나가기 말고도 고를 일이 있는 건물인지 — 교회 · 학자 저택 따위.</summary>
    private static bool HasOtherWork(Facility facility, in TownWorks.TownState state) =>
        TownWorks.LinesOf(facility, state with { PatronRow = null, PatronBribe = false, PatronBorrow = false }).Count > 1;

    /// <summary>그 건물의 명령 창을 짓는 데 쓰는 이 도시의 형편.</summary>
    private TownWorks.TownState TownStateOf(Facility facility, int code, uint teachMask, Patron? patron) =>
            new TownWorks.TownState(
                Teaches: TownWorks.Teaches(teachMask),
                Poor: _player.Gold <= Lodging.OddJobMaxGold,   // 0x0047FE70 의 jle — 100닢이면 뜬다
                // 원본도 알릴 것이 있고 <b>모항</b>일 때만 줄을 켠다(0x00476DE0).
                // 항구가 없는 모항(프랑스로 망명한 파리 따위)은 발표할 곳이 없어 성문이 대신 받는다 — 원본에 없는 길이다.
                // 항구가 있는 도시의 성문에는 안 선다.
                CanAnnounce: _cityId == _player.HomePort
                             && (facility.Kind != FacilityKind.Gate || !_harborPlaced)
                             && Port.Announceable().Count > 0,
                PatronRow: patron == null ? null : Patrons.PatronRow(patron),
                PatronBribe: patron != null && Patrons.CanBribe(patron),
                PatronBorrow: patron != null && Patrons.CanBorrow(patron, KindsHere.Contains("항구")),
                Commented: Commented(code),
                Drinks: facility.Kind == FacilityKind.Tavern ? DrinkNames : null,
                Contracted: facility.Kind == FacilityKind.Tavern && Guests.HasRumor,
                HasHeir: Home.HasBornChild(_player),
                HasSon: Home.EldestSon(_player) != null,
                HasBooks: _game.Books?.InLibrary(_cityId, _player.Date.Year).Count > 0,
                Wed: Home.CanLeaveHeir(_player),
                CanExile: facility.Kind == FacilityKind.Palace && Engine.Town.Exile.Offered(_player, _cityId, _game.CityRows, _game.Nations),
                ExileReady: facility.Kind == FacilityKind.Palace
                            && Engine.Town.Exile.Ready(_player, _cityId, patron == null ? -1 : _player.ClosenessOf(patron.Name)),
                CanJoinPirates: facility.Kind == FacilityKind.Other && code == PiracyGovernorCode
                                && Engine.Town.Piracy.Offered(_player, _cityId));

    /// <summary>
    /// 그 건물에 <b>해설</b> 줄이 붙는지 — 발견물인 건물을 이미 발견했고 해설 글이 있을 때다.
    /// </summary>
    private bool Commented(int code) =>
        BuildingAt(code) is { } b && b.IsDiscovery && b.Comment.Length > 0
        && _player.HasFound(b.Discovery);

    /// <summary>
    /// 지금 서 있는 건물들 — 건물 표에 있어도 건물 낱말 비트가 꺼져 있으면 뺀다(<see cref="CityExeTable.HasBuilding"/>).
    /// 스톡홀름·이스파한·우르겐치·카슈가르 왕궁은 역사 대본이 세우기 전까지 안 들어가진다.
    /// </summary>
    /// <remarks>
    /// 차례는 <b>건물 코드 차례</b>다 — 원본은 도시 낱말(<c>+0x1C</c>)의 비트 0~15 를 훑어(<c>0x00491D58</c>)
    /// 자리가 겹치면 <b>코드가 낮은 건물</b>을 집는다. 맵 포인트 목록도 같은 차례다.
    /// </remarks>
    private List<CityBuildingTable.Building> Standing(int cityId) =>
        [.. _table.InCity(cityId)
                  .Where(b => _game.CityRows?.HasBuilding(cityId, b.Code) ?? true)
                  // 자택은 <b>모항</b>에만 선다 — 새 판이 고른 나라의 모항에만 비트 11 을 세운다(0x0045E449).
                  // 건물 표에는 리스본 · 세비야 둘 다 있어, 안 가리면 남의 나라 자택에도 들어가졌다.
                  .Where(b => b.Code != CityExeTable.HomeCode || _player.HomePort < 0 || cityId == _player.HomePort)
                  .OrderBy(b => b.Code)];

    /// <summary>그 자리의 건물 줄. 못 찾으면 null.</summary>
    private CityBuildingTable.Building? BuildingAt(int code)
    {
        foreach (var b in _table.InCity(_cityId))
            if (b.Code == code) return b;
        return null;
    }

    /// <summary>발견한 건물의 해설 — 그림과 글을 함께 낸다.</summary>
    private void ShowComment(int code)
    {
        if (BuildingAt(code) is not { } b) return;
        DiscoveryDialog.Show(this, _game.Stills, b.Picture, b.Comment, title: b.Name);
    }

    /// <summary>
    /// 도구 창에서 문화권이 갈렸다 — 이 마을 것을 다시 묻고, 그 값을 품고 있는 시설을 놓는다.
    /// </summary>
    /// <remarks>
    /// 시설 창은 한 번 지으면 그대로 두고 쓴다(<see cref="Yard"/> 따위). 문화권을 지을 때
    /// 받아 들고 있으므로 놓아 주지 않으면 <b>옛 얼굴이 그대로</b> 나온다. 놓기만 하면
    /// 다음에 그 시설을 누를 때 새 문화권으로 다시 지어진다.
    /// </remarks>
    private void OnCultureChanged()
    {
        _cultureNo = _game.CityRows?.CultureOf(_cityId) ?? 0;
        _culture = _game.CultureOf(_cityId);

        _yard = null;      // 조선소 — 화자 얼굴
        _books = null;     // 도서관 — 사서 얼굴
        _guests = null;    // 술집·여관 — 주인 얼굴과 손님 그림
        _shop = null;      // 시장 — 장사꾼 얼굴
    }

    /// <summary>항구의 건물 코드. 배에서 곧바로 항구 창을 열 때 쓴다.</summary>
    private const int HarborCode = 0;

    /// <summary>성문의 건물 코드(<c>0x004A260D</c> 이 10 과 견준다).</summary>
    private const int GateCode = 10;

    /// <summary>
    /// 이 건물의 수련 자리 — 조합 · 교회 · 학자 저택. 건물마다 사람도 말도 달라
    /// 그 건물의 코드로 짓는다.
    /// </summary>
    private TrainingMenu Training(int buildingCode) =>
        new(this, _game, buildingCode, _cultureNo, _table, _cityId, PatronFaceAt(buildingCode));

    /// <summary>
    /// 그 건물에 앉은 후원자의 얼굴. 없으면 null — 그때는 화자표의 시설 사람이 선다.
    /// </summary>
    /// <remarks>
    /// 원본은 대사 얼굴을 시설 객체 <c>+0x88</c> 에서 꺼내는데, 후원자가 앉은 건물이면 그 자리가 <b>후원자</b>다 —
    /// 교회 수련에서 신부 대신 그 교회 후원자(페르난 마르틴스 따위)가 말한다.
    /// </remarks>
    private uint[]? PatronFaceAt(int buildingCode)
    {
        var building = _table.InCity(_cityId).FirstOrDefault(b => b.Code == buildingCode);
        if (building.Kind is not { Length: > 0 } kind || PatronAt(buildingCode, kind) is not { } patron) return null;
        return _game.Sponsors?.FindByName(patron.Name) is { } sponsor
            ? _game.Faces?.TryGetBgra(sponsor.Face, sponsor.IsFemale)
            : null;
    }

    /// <summary>이 마을 도서관 — 사서 인사와 서가는 도서관이 든다.</summary>
    private LibraryMenu Books => _books ??=
        new LibraryMenu(this, _game, _cityId, _cityName, _cultureNo, _table);

    private LibraryMenu? _books;

    /// <summary>이 마을 후원자 — 설득·보고·계약은 자리가 아니라 사람이 든다.</summary>
    private PatronMenu Patrons => _patronMenu ??=
        new PatronMenu(this, _game, _cityName, Menu, _cityMenu, _cityTrack, _cultureNo, _cityId);

    private PatronMenu? _patronMenu;

    /// <summary>이 마을 술집·여관에 앉은 사람들 — 말을 거는 일은 사람 쪽이 든다.</summary>
    private TavernMenu Guests => _guests ??=
        new TavernMenu(this, _game, _cityId, _culture, _cultureNo, HideMenu, CloseMenu,
                       // 모드 「여급 보고 대행」 — 계약 도시로 지은 후원자 차림.
                       () => PatronMenu.ForContract(this, _game, Menu, _cityMenu, _cityTrack, _cultureNo))
        {
            DrinkList = () => [.. Drinks.Zip(DrinkNames, (drink, row) => (drink, row, DrinkNameOf(drink)))],
            ShowCityOnMap = (owner, city) => (Owner as WorldMapWindow)?.ShowCityOnMap(owner, city),
        };

    /// <summary>
    /// 손님과 이야기하는 동안 시설 명령 창을 감춘다.
    /// </summary>
    /// <remarks>
    /// 원본은 손님을 누르면 <b>명령 창을 지우고 그 자리에</b> "말을 건다 · 무시한다" 를
    /// 낸다. 우리는 창이 따로라 겹쳐 보였다 — 이야기하는 동안만 접어 둔다.
    /// </remarks>
    private void HideMenu(bool hide)
    {
        if (Menus.FacilityWindow is not { } window) return;
        window.Visibility = hide ? Visibility.Hidden : Visibility.Visible;
        // 창은 Visibility 를 바꿔도 <b>곧바로</b> 안 뜬다 — WPF 가 띄우기를 줄에 세워 둔다. 그대로 두면 바로 뒤에 여는
        // 알림 창보다 명령 창이 <b>늦게</b> 떠서 알림을 덮는다(여관에서 묵고 말을 배웠을 때 「…어를 조금 습득했다!」가
        // 여관 창 밑에 깔렸다). 줄에 선 것을 여기서 비워 명령 창을 먼저 띄운다.
        if (!hide) Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private TavernMenu? _guests;

    /// <summary>이 마을 시장 — 인사도 사고파는 창도 시장이 든다.</summary>
    private MarketMenu Shop => _shop ??=
        new MarketMenu(this, _game, _cityId, _cultureNo, Market);

    private MarketMenu? _shop;

    /// <summary>이 마을 항구 — 함대·선원·발표는 도시가 아니라 항구가 한다.</summary>
    private HarborMenu Port => _port ??= new HarborMenu(this, _game, Menu, _cityId, _cultureNo);

    private HarborMenu? _port;

    /// <summary>이 마을 자택 — 휴양·저금은 도시가 아니라 집이 한다.</summary>
    private HomeMenu HomeRooms => _home ??= new HomeMenu(this, _game, Menu);

    private HomeMenu? _home;

    /// <summary>
    /// 이 마을 조선소. 배를 손보는 일은 도시가 아니라 조선소가 한다
    /// (<see cref="ShipyardMenu"/>) — 이 창은 명령 창과 시세만 대 준다.
    /// </summary>
    private ShipyardMenu Yard => _yard ??=
        new ShipyardMenu(this, _game, Menu, _cityId, _cultureNo,
                         Market?.Rates.Of(_cityId) ?? 100);

    private ShipyardMenu? _yard;

    /// <summary>도시 커맨드 창. 그림 안이 아니라 제 창으로 띄운다.</summary>
    /// <summary>도시 커맨드 창. 줄 안에서 겹치고 되돌아갈 때 쓴다.</summary>
    private GameMenuHost _cityMenu => Menus.City;

    /// <summary>도시 커맨드 창을 누른 자리에 띄운다.</summary>
    private void ShowCityMenu(string cityName, Point at) =>
        Menus.ShowCity(() => CityMenu(cityName), at);

    /// <summary>창 안의 자리를 화면 자리(WPF 단위)로. 창을 그 자리에 띄울 때 쓴다.</summary>
    private Point ToScreen(Point at)
    {
        var device = PointToScreen(at);
        var source = PresentationSource.FromVisual(this);
        return source == null
            ? device
            : source.CompositionTarget.TransformFromDevice.Transform(device);
    }

    private void CloseCityMenu() => Menus.CloseCity();

    /// <summary>
    /// 시장에서 사고파는 규칙. 처음 쓸 때 한 번만 짓는다 — 아이템 표를 못 읽으면 null 이고,
    /// 그러면 "구입" 줄이 흐린 채로 남는다.
    /// </summary>
    private Market? Market
    {
        get
        {
            if (_market != null || _marketTried) return _market;
            _marketTried = true;

            var items = _game.Items;
            if (items == null)
            {
                System.Diagnostics.Debug.WriteLine($"[City] 아이템 표 없음: {ItemTable.LastError}");
                return null;
            }
            _market = new Market(items, _game.Rates, _game.CityRows);
            return _market;
        }
    }

    private Market? _market;
    private bool _marketTried;

    /// <summary>교역소 매매 규칙. 교역소 표 · 교역품 표를 못 읽으면 null 이고 「매매」 줄이 흐리다.</summary>
    private TradePost? TradeRules =>
        _tradePost ??= _game.Trade is { } trade && _game.Goods is { } goods
            ? new TradePost(trade, goods, _game.Rates, _game.CityRows, _game.Nations, _game.Discoveries?.Table)
            : null;

    private TradePost? _tradePost;

    /// <summary>이 건물에 앉아 있는 후원자. 없으면 null.</summary>
    /// <remarks>
    /// 후원자는 도시·건물 코드로 앉는다(<see cref="PatronMenu.At"/>). <b>항구에는 안 앉힌다</b> — 후원자 표에서 에라스무스만
    /// 런던 건물 0(런던항)을 가리키는데, 항구 차림표에는 설득 줄이 없고 문간 관문(0x0040D370)도 후원자 건물 다섯 벌에만
    /// 있어, 앉혀 봐야 항구 문에서 명성을 재고 집사 얼굴이 바뀌는 탈만 난다. 원본은 코드 0 시설에 후원자를 물리지 않아
    /// (<c>0x0044E5C0</c> 을 가진 시설 코드는 2·3·12·13·14·15뿐) 그를 아무 데서도 못 만난다 — 우리는 런던 교회에 앉힌다
    /// (<see cref="Engine.Table.SponsorTable.SeatedAt"/>).
    /// </remarks>
    private Patron? PatronAt(int code, string kind) =>
        kind == "항구" || code == HarborCode ? null : Patrons.At(code, kind, KindsHere);

    /// <summary>이 도시에 있는 건물 종류들. 후원자를 앉힐 자리를 고를 때 쓴다.</summary>
    private HashSet<string> KindsHere =>
        _kindsHere ??= [.. _table.InCity(_cityId).Select(b => b.Kind)];

    private HashSet<string>? _kindsHere;

    /// <summary>이 고장 술집이 파는 술. 도시 표의 지역 무리로 고른다.</summary>
    private List<DrinkTable.Drink> Drinks =>
        _drinks ??= _game.Drinks is { } table && _game.CityRows is { } rows
            ? table.InCity(_cityId, rows.RegionOf(_cityId))
            : [];

    private List<DrinkTable.Drink>? _drinks;

    /// <summary>술집 명령 창에 적을 술 이름들.</summary>
    /// <remarks>
    /// 겉모습 이름이 겹치면(남중국의 노주 · 소주가 둘 다 「투명한 술」) 값을 붙여 가른다(제보 — 같은 줄이 둘 떠서 둘째를 눌러도 첫째 술이 나왔다).
    /// </remarks>
    private const string DrinkPriced = "{0} ({1}닢)";

    private List<string> DrinkNames
    {
        get
        {
            var names = Drinks.Select(DrinkNameOf).ToList();
            var shown = new List<string>(names.Count);
            for (int i = 0; i < names.Count; i++)
                shown.Add(names.Count(n => n == names[i]) > 1
                    ? string.Format(Lang.T(DrinkPriced), names[i], Math.Max(_game.Rates.Of(_cityId) * Drinks[i].Price / 100, 1))
                    : names[i]);
            return shown;
        }
    }

    /// <summary>
    /// 술 줄에 적을 이름. 그 고장 말을 둘 이상 알아야 진짜 이름이 나온다 —
    /// 모르면 "붉은 술" 처럼 겉모습으로 부른다(<c>0x0042FB20</c>).
    /// </summary>
    /// <remarks>
    /// 원본은 제독과 주인이 함께 하는 말의 수준만 본다(<c>0x00478050</c>). 우리는 주인 말을 부관 · 통역이 옮겨 주므로(<see cref="Engine.Town.KeeperTongue"/>)
    /// 옮겨 주는 사람이 그 말을 알면 술 이름도 진짜로 옮긴다 — 「붉은 술은 4닢입니다」라고 통역하던 것을 고쳤다(버그 리포트 #13).
    /// </remarks>
    private string DrinkNameOf(DrinkTable.Drink drink) => DrinkTable.NameFor(drink, DrinkTongue);

    /// <summary>술 이름을 알아듣는 수준 — 이 건물 주인 말을 제독 또는 옮겨 주는 부하가 아는 만큼. 건물 밖이면 도시 말 수준.</summary>
    private int DrinkTongue =>
        Engine.Town.KeeperTongue.Here is { } here && here() is var hear
            ? Math.Max(hear.Level, hear.Relayer != null ? hear.RelayerLevel : 0)
            : CityTongue;

    /// <summary>이 도시 말을 얼마나 아는지. 나라를 모르면 0 이다.</summary>
    private int CityTongue
    {
        get
        {
            var langs = _game.CityLanguages(_cityId);
            return langs.Count == 0 ? 0 : langs.Max(l => _player.SpeaksOf(Skill.Languages[l]));
        }
    }

    /// <summary>그 줄이 술이면 어느 술인지. 아니면 null.</summary>
    private DrinkTable.Drink? DrinkAt(string item)
    {
        // 줄 차례로 찾는다 — 겉모습 이름이 겹쳐도 그 줄의 술이다.
        int at = DrinkNames.IndexOf(item);
        if (at >= 0 && at < Drinks.Count) return Drinks[at];
        // 차림표를 지을 때와 누를 때 말 수준이 달라질 수 있다(제보 — 라호르 「흰 술」을 눌러도 안 마셔졌다). 차림표는 주인 말 셈이
        // 걸리기 전에 도시 말로 지어 겉모습 이름이 섰는데, 누를 때는 주인이 가르치는 말까지 쳐서 진짜 이름으로 찾았다.
        // 진짜 이름 · 겉모습 이름(값이 붙은 것 포함) 어느 쪽이든 받는다.
        for (int i = 0; i < Drinks.Count; i++)
        {
            var d = Drinks[i];
            foreach (string name in new[] { d.Name, d.Alias })
                if (item == name || item.StartsWith(name + " (", StringComparison.Ordinal)
                    || item == Lang.T(name) || item.StartsWith(Lang.T(name), StringComparison.Ordinal) && item.Contains('（'))
                    return d;
        }
        return null;
    }

    /// <summary>
    /// 성문의 「탐험을 떠난다」 관문 — 나서도 좋으면 true.
    /// </summary>
    /// <remarks>
    /// 원본의 <c>0x00468900</c> 이다.
    /// <code>
    ///   468903  편성 안 된 배가 있나(0x004688A0)   — 있으면 못 나간다
    ///   468910  함대 선원 수(0x0040E360) &gt; 0      — 있으면 그대로 나간다
    ///   468919  부하 첫 자리가 찼나(0x00468EF0)
    ///     찼으면  "제독, 저희들만으로 탐험을 하는 것은 무모한 짓입니다! …"  (0x00551AF0)
    ///     비었으면 "성밖은 위험하다. 통행을 금지한다."                     (0x00551B50)
    /// </code>
    /// 선원 수는 함대 물건(<c>0x005B3928</c>)을 훑어 배마다 탄 사람을 더한 값이고,
    /// 부하 자리는 제독 물건(<c>0x005B60A0</c>)의 0번 자리다
    /// (<c>0x0047CC60</c> 이 그 자리의 인물을 찾아 준다 — 항구에서 인사하는 그 부관이다).
    ///
    /// 맨 앞의 「편성돼 있지 않은 선박」은 이 마을에 <b>맡겨 둔 배</b>가 있을 때다
    /// (<c>0x004688E1</c>) — 출항 쪽과 한 함수이고 글만 갈린다
    /// (<see cref="HarborMenu.ConfirmSail"/>).
    /// </remarks>
    /// <param name="buildingCode">성문의 건물 코드 — 막아서는 병사 얼굴을 화자표에서 집는다.</param>
    private bool CanExplore(int buildingCode)
    {
        // 맡겨 둔 배가 있으면 탐험대를 못 모은다(0x004688E1) — 부관 있고 없고로 두 벌이다.
        // 모항에서는 안 본다(0x004688A8 의 도시 +0x1D 비트 8).
        if (_cityId != _player.HomePort && _player.DockedAt(_cityId).Count > 0)
        {
            const string word = "항구에 편성돼 있지 않은 선박이 있습니다! 탐험대를 모집할 수 없습니다.";
            if (Port.MateFace() is { } who)
                ConfirmDialog.Tell(this, "제독, " + word, face: who);
            else
                ConfirmDialog.Tell(this, word);
            return false;
        }

        if (_player.Crew > 0) return true;

        // 부하가 있으면 부하가 말리고, 없으면 성문 병사가 막아선다.
        if (Port.MateFace() is { } mate)
        {
            ConfirmDialog.Tell(this, "제독, 저희들만으로 탐험을 하는 것은 무모한 짓입니다! "
                                   + "항구에서 사람을 모집한 후로 합시다.", face: mate);
            return false;
        }

        ConfirmDialog.Tell(this, "성밖은 위험하다. 통행을 금지한다.",
                           face: _game.SpeakerFace(buildingCode, _cultureNo));
        return false;
    }

    // ── ITownScreen — 시설 명령 창이 이 화면에 시키는 일들 ──────────────────
    //
    // 어느 줄이 무슨 일인지는 TownWorks 가 알고, 그 일에 손을 달아 주는 것은 TownMenu 다.
    // 여기 있는 것은 <b>실제로 창을 띄우고 값을 세는</b> 몫뿐이다.

    // 함대가 이 도시에 닻을 내려야 한다 — 걸어 들어온 마을에서는 출항·보급·선원편성이 흐리다
    // (0x00476CBB · 0x00476D09 → 0x0040E1C0(도시, 1)).
    bool ITownScreen.HasShips => _player.FleetHere(_cityId, 1);
    bool ITownScreen.HasCrew => _player.Crew > 0;
    // 보관은 지닌 것이든 맡긴 것이든 하나라도 있으면 켜진다(0x00462407 — 소지품 · 보관품 둘 다 본다).
    bool ITownScreen.HasItems => _player.Items.Count > 0 || _player.Stored.Count > 0;
    bool ITownScreen.HasMates => _player.MateCount > 0;
    bool ITownScreen.CanBuyGoods => Market != null;
    bool ITownScreen.CanSellGoods => Market != null && _game.Items != null;
    bool ITownScreen.CanFormFleet => _player.FleetHere(_cityId) && Port.CanFormFleet;   // 0x0046A1CC
    bool ITownScreen.CanRepairShip => Yard.CanRepair;
    // 줄은 함대가 이 도시에 닿아 있는지만 본다(0x0044BD60) — 한 척뿐이면 눌러서 「기함을 처분하는 일은 불가능합니다!」(0x0044B96F).
    bool ITownScreen.CanSellShip => _player.FleetHere(_cityId, 1);
    bool ITownScreen.CanRefitShip => _player.FleetHere(_cityId, 1);                              // 0x0044BD69
    bool ITownScreen.CanRead => Books.CanRead;
    bool ITownScreen.CanLeaveHeir => Home.CanLeaveHeir(_player);
    bool ITownScreen.CanSucceed => Home.EldestSon(_player) != null;
    bool ITownScreen.CanEducate => _player.Children.Count > 0;

    // 「후원자 건물 나섬」(갈래 5)은 창이 닫힐 때(Menus 의 onFacilityClosed) 올린다 — 나가기 줄만이 아니라
    // ESC · 설득 끝으로 나서도 돌아야 한다.
    void ITownScreen.CloseMenu() => CloseMenu();

    /// <summary>명령 줄을 고르기 전에 「건물 명령 고름」 사건(갈래 4, <c>0x004A248C</c>)을 본다. 막아야 하면 true.</summary>
    bool ITownScreen.StoryCommand(int code, int row) => RunStory(Engine.Disev.DisevEvent.PickCommand(code, row));

    /// <summary>
    /// 게임을 끝낸다(<c>0x0044AF40</c>) — 그림 0x0B 와 CONTINUE? 뒤 첫 화면으로 돌아간다.
    /// 끝난 까닭 0·4·5·6 은 그림 0x0B, 1·2 는 0x0C, 3 은 0x0D 다(<c>0x00410CA1</c> 뜀표).
    /// </summary>
    internal void EndGame()
    {
        CloseMenu();
        GameOverDialog.Show(this, _game.EventStills, GameOverDialog.MutinyLost, bgm: _game.Bgm);
        if (Owner is WorldMapWindow map) Dispatcher.BeginInvoke(map.ReturnToTitle);
    }

    void ITownScreen.LeaveTavern()
    {
        Guests.Challenged();
        CloseMenu();
    }

    // 수련을 눌러도 인사는 다시 안 한다 — 조합 인사(0x004AC840)는 들어설 때 한 번뿐이다(0x004AC880 → 0x00491470).
    void ITownScreen.Train(int buildingCode, uint teachMask) => Training(buildingCode).Teach(teachMask);

    void ITownScreen.OpenSystemMenu() => Menu.Push(SystemMenu);

    /// <summary>
    /// 설득 — 끝나면 <b>그 건물에서 나온다</b>.
    /// </summary>
    /// <remarks>
    /// 원본도 설득이 끝나면 명령 창으로 안 돌아가고 도시 그림으로 물러선다. 시설의
    /// "고른 것 처리"(<c>0x0044ED1A</c>)가 <b>설득 본체가 돌려준 값을 그대로 제 반환값으로
    /// 내보내므로</b>(<c>0x0044ED28</c> → <c>0x0044ED30</c> → <c>0x0044EE05</c>) 설득이
    /// 화면을 접을 수 있다 — 다른 줄들은 제 값을 따로 만들어 낸다.
    ///
    /// 문전박대도 마찬가지다. 명성이 모자라 집사가 돌려보내면 원본은 그 자리에서 도시
    /// 그림으로 돌아간다(<see cref="PatronMenu.Persuade"/>).
    /// </remarks>
    void ITownScreen.Persuade(Patron patron)
    {
        Patrons.Persuade(patron, church: _openKind == FacilityKind.Church);
        CloseMenu();
    }

    void ITownScreen.HearInfo() => Guests.HearInfo();
    bool ITownScreen.CanPlayPoker => Engine.Town.Poker.CanPlayIn(_cultureNo);
    void ITownScreen.PlayPoker() => Guests.PlayPoker();
    void ITownScreen.Report(Patron patron) => Patrons.Report(patron);
    void ITownScreen.BreakContract(Patron patron) => Patrons.BreakContract(patron);
    void ITownScreen.BribeInspector(Patron patron) => Patrons.BribeInspector(patron);
    void ITownScreen.BorrowShips(Patron patron) => Patrons.BorrowShips(patron);

    void ITownScreen.Sail() => Sail(sure: false);

    /// <summary>이 도시에서 배로 떠날 수 있는지 — 함대가 여기 있어야 한다(항구 「출항」 줄과 같은 조건).</summary>
    internal bool CanSailOut => _player.FleetHere(_cityId, 1);

    /// <summary>
    /// 자동항해 목적지를 골랐을 때 — 어느 건물에 있든 그 자리에서 출항한다. 떠났으면 참.
    /// </summary>
    /// <remarks>원본에는 없는 길이다. 출항 관문(<see cref="HarborMenu.ConfirmSail"/>)은 그대로 거친다.</remarks>
    internal bool SailNow()
    {
        if (!CanSailOut) return false;
        // 시설 창을 먼저 닫지 않는다(제보 — 항구를 연 채 세계지도에서 자동이동하면 출항 없이 항구만 닫혔다). 창은 접히는 연출 뒤에
        // 닫히는데, 그동안 관문 물음창(보급 · 선원 모자람)이 그 창을 주인으로 떠서 함께 닫히며 「아니오」로 끝났다.
        // 떠나면 도시 화면이 닫히며 시설 창도 따라 닫힌다.
        return Sail(sure: true);
    }

    private bool Sail(bool sure)
    {
        if (!Port.ConfirmSail(sure)) return false;
        Sailed = true;
        SailedOnArrival = _arrived;
        // 마을에서 걸어 나와 출항하면 항구 칸 6(0x00477310)이 0x004A2AD0(10, 2)를 돌려 삐짐을 다 푼다.
        // 닿자마자 곧장 떠나면(+0x98) 그 칸이 아무것도 안 한다. 열흘은 지도 창이 보낸다.
        if (!_arrived) _player.ClearSulks();
        _gateway = null;
        Close();
        return true;
    }

    void ITownScreen.Explore(int buildingCode)
    {
        if (!CanExplore(buildingCode)) return;

        // 관문을 넘으면 한 번 더 묻는다(0x0046894F). 글 둘을 넘기지만 0x00469680 이
        // <b>부관 있고 없고로 하나만</b> 고른다 — 제목 띠가 아니다.
        // 준비하는 날수는 성문을 나설 때 도는 PassPortDays 가 쓰는 모드 값(GameSettings.PortDays, 원본 10)이다 — 말도 그 값으로.
        if (!ConfirmDialog.Ask(this, _game.Player.MateAt(0).Length > 0
                ? $"탐험을 떠납니까? 준비하는데 {Local.Settings.GameSettings.PortDays}일 걸립니다. 좋습니까?"
                : "탐험하러 출발하십니까?")) return;

        Explored = true;
        // 성문 칸 6(0x00468770)이 0x004A2AD0(10, 2) — 탐험을 떠나면 삐짐이 다 풀린다.
        _player.ClearSulks();
        _gateway = null;
        Close();
    }

    /// <summary>
    /// 걸어갈 자동이동을 골랐을 때 — 성문의 「탐험을 떠난다」처럼 나선다. 떠났으면 참. 관문(맡겨 둔 배 · 선원 없음)은 그대로 거치고,
    /// 떠나겠느냐는 물음은 이미 목적지를 골랐으니 안 묻는다(<see cref="SailNow"/> 와 같다).
    /// </summary>
    internal bool WalkNow()
    {
        if (!CanExplore(GateCode)) return false;
        Explored = true;
        _player.ClearSulks();
        _gateway = null;
        Close();
        return true;
    }

    /// <summary>화면 밖 시험 — 묻지 않고 성문으로 나선다(<see cref="ITownScreen.Explore"/> 의 끝과 같다).</summary>
    internal void ExploreForTest()
    {
        Explored = true;
        _gateway = null;
        Close();
    }

    /// <summary>화면 밖 시험(<c>CDS_DIALOG=patrons:…:city</c>) — 도시 커맨드 「후원자 정보」처럼 스폰서 일람을 이 창 위에 낸다.</summary>
    internal void ShowPatronsForTest() => Patrons.ShowPatrons();

    /// <summary>화면 밖 시험 — 술집에 들어 인사를 듣고 「정보를 듣는다」를 누른 것처럼.</summary>
    internal void HearInfoForTest()
    {
        Guests.Greet();
        Guests.HearInfo();
    }

    void ITownScreen.ShowComment(int buildingCode) => ShowComment(buildingCode);

    void ITownScreen.OpenFleetForm() => Menu.Push(Port.FleetMenu);
    void ITownScreen.OpenCrewForm() => Port.CrewForm();
    void ITownScreen.ShowPortCityInfo() => Port.CityInfo();

    void ITownScreen.Announce()
    {
        Port.Announce();
        // 다 알리고 나면 그 줄이 아예 사라져야 한다 — 줄 목록을 다시 지어 그리게 한다.
        Menu.Refresh();
    }

    void ITownScreen.Supply() =>
        SupplyDialog.Show(Menu.Window ?? this, _player, Market?.Rates.Of(_cityId) ?? 100,
                          _game.CityRows?.FlagsOf(_cityId) ?? 0,
                          Port.MateFace(),
                          c => (_game.Goods?.Find(c.Kind)?.Name ?? $"교역품 {c.Kind}",
                                c.Origin >= 0 ? $"{_game.CityName(c.Origin)}산" : ""));

    // 배를 사고팔고 고치면 함대 쪽지를 곧바로 고쳐 쓴다 — 도시 창 Activated 만 믿었더니, 구입 창이 닫히면
    // 시설 명령 창이 초점을 받아 도시 창이 활성화되지 않아 쪽지가 옛 함대로 남았다(버그 리포트 #84).
    void ITownScreen.BuyShip() { Yard.BuyShip(); RefreshShipLabel(); }
    void ITownScreen.SpecialOrder() { Yard.SpecialOrder(); RefreshShipLabel(); }
    bool ITownScreen.CanSpecialOrder => Yard.CanSpecialOrder;
    void ITownScreen.SellShip() { Yard.SellShip(); RefreshShipLabel(); }
    void ITownScreen.RepairShip() { Yard.RepairShip(); RefreshShipLabel(); }
    void ITownScreen.RefitShip() { Yard.RefitShip(); RefreshShipLabel(); }

    void ITownScreen.BuyGoods() => Shop.Buy();
    void ITownScreen.SellGoods() => Shop.Sell();
    bool ITownScreen.CanTrade => TradeRules != null;

    void ITownScreen.Trade()
    {
        // 함대가 없으면 매매가 안 열린다(0x004819BB → 0x00469680).
        if (!_player.FleetHere(_cityId, 1))
        {
            if (_player.MateAt(0).Length > 0 && _game.AideFace is { } aide)
                TalkDialog.Say(Menu.Window ?? this, aide, "", "제독, 배가 없습니다");
            else
                NoticeDialog.Show(Menu.Window ?? this, "배가 없습니다");
            return;
        }
        if (TradeRules is { } rules)
            TradePostDialog.Show(Menu.Window ?? this, _game, rules, _cityId, _player.CityName, _cultureNo);
    }

    void ITownScreen.TradeTalk() => TradeTalk();

    /// <summary>
    /// 왕궁 「망명」 — 금화를 바치고 그 왕궁의 나라로 국적을 옮긴다. 모항(자택)도 이 도시로 옮긴다(모드 「망명」, <see cref="Engine.Town.Exile"/>).
    /// </summary>
    /// <remarks>
    /// 차례는 이렇다 — 계약 중 · 의뢰 중이면 아래 띠에 적고 띠 소리를 낸다(왕궁 문간의 「명성치가 모자랍니다!」와 같은 자리,
    /// <see cref="PassFameGate"/>). 국왕과의 친밀도가 안 찼으면 부관이 막는다. 그다음에 드는 것(명성 · 금화)을 설명하는 창을 띄우고,
    /// 다 갖췄으면 금화가 깎이는데 괜찮은지 묻는다.
    /// </remarks>
    void ITownScreen.Exile(int code)
    {
        if (Engine.Town.Exile.NationAt(_cityId) is not { } nation || nation == _player.Nation) return;
        var owner = Menu.Window ?? this;
        string nationName = _game.Nations?.Find(nation)?.Name ?? "";

        if (Engine.Town.Exile.Busy(_player) is { } why)
        {
            (Owner as WorldMapWindow)?.Say(why);
            _game.Sfx?.Play(SoundBank.BandNoticePart);
            return;
        }

        var king = BuildingAt(code) is { } palace ? PatronAt(code, palace.Kind) : null;
        if (!Engine.Town.Exile.Trusted(king == null ? -1 : _player.ClosenessOf(king.Name)))
        {
            _game.Sfx?.Play(SoundBank.BandNoticePart);
            // 친밀도가 더 필요하다는 것을 그 왕궁 주인 이름으로 알린다 — 수는 적지 않는다(버그 리포트 #8, 사용자 요청).
            string lord = king == null ? "국왕 폐하" : $"{king.Name} {_game.Sponsors?.FindByName(king.Name)?.Honorific ?? "각하"}";
            string NotTrusted = $"제독, 아직 {lord}의 신임이 두텁지 않습니다. 망명을 청하려면 친밀도가 더 필요합니다";
            if (_player.MateAt(0).Length > 0 && _game.AideFace is { } aide)
                TalkDialog.Say(owner, aide, "", NotTrusted);
            else
                NoticeDialog.Show(owner, NotTrusted);
            return;
        }

        string nl = Environment.NewLine;
        string needs = $"{nationName}에 망명하려면 다음이 필요합니다{nl}"
                       + $"· 명성 {Engine.Town.Exile.Fame} 이상 (지금 {_player.Fame}){nl}"
                       + $"· 금화 {Engine.Town.Exile.Fee}닢 (지금 {_player.Gold}닢){nl}"
                       + $"망명하면 국적이 {nationName}{GameUi.Josa(nationName, "으로", "로")} 바뀌고 자택도 {_player.CityName}{GameUi.Josa(_player.CityName, "으로", "로")} 옮겨집니다";
        if (!Engine.Town.Exile.Affords(_player))
        {
            NoticeDialog.Show(owner, needs + nl + (_player.Fame < Engine.Town.Exile.Fame ? "명성이 모자랍니다" : "금화가 모자랍니다"),
                              Facility.Exile);
            return;
        }
        if (!ConfirmDialog.Ask(owner, needs + nl + $"금화 {Engine.Town.Exile.Fee}닢과 명성 {Engine.Town.Exile.FameCost}이 깎이는데 괜찮겠습니까?",
                               title: Facility.Exile))
            return;
        if (!LeaveDockedShips(owner, Facility.Exile)) return;
        if (!_player.Pay(Engine.Town.Exile.Fee)) return;
        _player.AbandonDocked(_cityId);
        _player.Fame -= Engine.Town.Exile.FameCost;

        // 해적이 망명해 돌아가면 해적 가담으로 내려진 수배가 풀린다(Piracy).
        if (Engine.Town.Piracy.IsPirate(_player)) Engine.Town.Piracy.Pardon(_player, _game.CityRows, _game.Nations);
        _player.Nation = nation;
        _player.SetHomePort(_cityId);
        // 자택이 이 도시에 선다 — 도시 그림을 다시 열지 않아도 곧바로 들어가지게 판을 얹는다.
        if (Standing(_cityId).FirstOrDefault(b => b.Code == CityExeTable.HomeCode) is { } home
            && !_spots.Any(s => s.Building.Code == home.Code))
            AddSpot(home, _pic);
        GameDialog.Show(owner, $"{nationName}에 망명했습니다{Environment.NewLine}자택이 {_player.CityName}{GameUi.Josa(_player.CityName, "으로", "로")} 옮겨졌습니다");
        Menu.Refresh();
    }

    /// <summary>
    /// 모항을 옮기기 전에 — 다른 마을에 맡겨 둔 배가 있으면 두고 가야 한다고 묻는다. 없거나 괜찮다고 하면 true.
    /// </summary>
    /// <remarks>
    /// 맡긴 배가 있는 마을은 모항이 아니면 출항 · 탐험이 막혀(<c>0x004688A0</c>), 옛 모항에 맡긴 배가 그 마을을 막았다(버그 리포트 #119).
    /// 원본은 모항이 안 바뀌어 이런 물음이 없다. 이 마을(새 모항)에 맡긴 배는 그대로 남는다.
    /// </remarks>
    private bool LeaveDockedShips(Window owner, string title)
    {
        var lines = FleetInfoDialog.DockedLines(_player, _game, except: _cityId);
        if (lines.Count == 0) return true;
        string nl = Environment.NewLine;
        return ConfirmDialog.Ask(owner, $"다른 마을에 맡겨 둔 배가 있습니다. 모항을 옮기면 이 배들은 잃게 됩니다.{nl}"
                                        + string.Join(nl, lines.Select(l => "· " + l)) + nl
                                        + "그래도 괜찮겠습니까?", title: title);
    }

    /// <summary>나소 총독부의 건물 코드 — 「해적 가담」 줄이 서는 자리.</summary>
    private const int PiracyGovernorCode = 12;

    /// <summary>
    /// 나소 총독부 「해적 가담」 — 해적 공화국으로 국적과 자택을 옮기고, 모든 나라의 모든 후원자가 수배를 내린다(<see cref="Engine.Town.Piracy"/>).
    /// </summary>
    /// <remarks>계약 중 · 의뢰 중이면 망명처럼 아래 띠에 적고 막는다. 고르기 전에 무엇이 달라지는지 묻는다.</remarks>
    void ITownScreen.JoinPirates(int code)
    {
        if (!Engine.Town.Piracy.Offered(_player, _cityId)) return;
        var owner = Menu.Window ?? this;
        if (Engine.Town.Exile.Busy(_player) is { } why)
        {
            (Owner as WorldMapWindow)?.Say(why);
            _game.Sfx?.Play(SoundBank.BandNoticePart);
            return;
        }

        string nationName = _game.Nations?.Find(Engine.Town.Piracy.Nation)?.Name ?? "해적 공화국";
        string nl = Environment.NewLine;
        if (!ConfirmDialog.Ask(owner, $"{nationName}에 가담하겠습니까?{nl}"
                                      + $"· 국적이 {nationName}{GameUi.Josa(nationName, "으로", "로")} 바뀌고 자택이 {_player.CityName}{GameUi.Josa(_player.CityName, "으로", "로")} 옮겨집니다{nl}"
                                      + $"· 항구를 가진 모든 나라와 적대가 됩니다{nl}"
                                      + $"· 모든 나라의 모든 후원자가 수배를 내려 추격대와 현상금 사냥꾼이 쫓아옵니다{nl}"
                                      + "· 돌아가려면 왕궁에서 망명해야 합니다",
                               title: Facility.JoinPirates))
            return;
        // 한 번 더 묻는다(요청) — 모든 나라가 적이 되어 쉽게 되돌릴 수 없다.
        if (!ConfirmDialog.Ask(owner, $"정말 괜찮겠습니까?{nl}해적이 되면 게임이 아주 어렵고 고통스러워질 수 있습니다.{nl}"
                                      + $"어느 항구에도 마음대로 들어갈 수 없고, 바다에서도 도시에서도 쉴 새 없이 쫓기게 됩니다.{nl}"
                                      + "그래도 감수할 준비가 되었습니까?",
                               title: Facility.JoinPirates))
            return;
        if (!LeaveDockedShips(owner, Facility.JoinPirates)) return;

        _player.AbandonDocked(_cityId);
        int wanted = Engine.Town.Piracy.Join(_player, _game.Sponsors, _game.CityRows);
        // 자택이 이 도시에 선다 — 망명처럼 도시 그림을 다시 열지 않아도 곧바로 들어가지게 판을 얹는다.
        if (Standing(_cityId).FirstOrDefault(b => b.Code == CityExeTable.HomeCode) is { } home
            && !_spots.Any(s => s.Building.Code == home.Code))
            AddSpot(home, _pic);
        GameDialog.Show(owner, $"{nationName}에 가담했습니다{nl}자택이 {_player.CityName}{GameUi.Josa(_player.CityName, "으로", "로")} 옮겨졌습니다{nl}"
                               + $"후원자 {wanted}명이 수배를 내렸습니다");
        Menu.Refresh();
    }

    /// <summary>
    /// 조합 「의뢰」 — 맡을 수 있는 의뢰 목록을 띄운다. 줄은 늘 서고, 의뢰가 없으면 없다고 알린다. 원본에 없는 줄이다(요청).
    /// </summary>
    /// <remarks>
    /// 지금 의뢰는 하나다 — 모드 「작위」에서 작위를 받아 다음 보관함 넓히기에 닿으면 「창고 목재 배송」이 오른다
    /// (<see cref="Engine.Town.Nobility.StoreQuestOffered"/>).
    /// </remarks>
    void ITownScreen.GuildQuest()
    {
        var quests = new List<(string Text, Action? Run)>();
        if (Engine.Town.Nobility.StoreQuestOffered(_player))
            quests.Add((_player.StoreQuestTaken ? $"{StoreQuestName} (수행 중)" : StoreQuestName, StoreQuest));
        if (quests.Count == 0)
        {
            NoticeDialog.Show(Menu.Window ?? this, "지금 맡을 수 있는 의뢰가 없습니다", Facility.GuildQuest);
            return;
        }
        quests.Add(("그만둔다", Menu.Pop));
        Menu.Push(() => new GameMenu("의뢰 목록", null, [.. quests]));
    }

    /// <summary>창고 의뢰가 목록에 오르는 이름.</summary>
    private const string StoreQuestName = "창고 목재 배송";

    /// <summary>
    /// 「창고 목재 배송」 — 자택 창고를 늘릴 목재 <see cref="Engine.Town.Nobility.TimberNeeded"/> 통을 실어 온다(모드 「작위」).
    /// 마치면 보관함 넓히기가 하나 풀린다. 맡는 곳도 넘기는 곳도 어느 조합이든 된다.
    /// </summary>
    private void StoreQuest()
    {
        var owner = Menu.Window ?? this;
        int need = Engine.Town.Nobility.TimberNeeded, aboard = Engine.Town.Nobility.TimberAboard(_player);
        string nl = Environment.NewLine;

        if (!_player.StoreQuestTaken)
        {
            if (!ConfirmDialog.Ask(owner, $"작위를 받으셨다니 축하드립니다. 자택 창고를 늘리려면 목재가 필요합니다.{nl}"
                                          + $"목재 {need}통을 실어 와 주시겠습니까?", title: Facility.GuildQuest))
                return;
            _player.SetStoreQuestTaken(true);
            GameDialog.Show(owner, $"목재 {need}통을 실어 조합에 가져오십시오{nl}어느 도시의 조합이든 받아 드립니다");
            Menu.Pop();
            return;
        }

        if (aboard < need)
        {
            NoticeDialog.Show(owner, $"목재 {need}통을 실어 오십시오 (지금 {aboard}통)", Facility.GuildQuest);
            return;
        }
        if (!ConfirmDialog.Ask(owner, $"목재 {need}통을 넘기겠습니까?", title: Facility.GuildQuest)) return;
        if (!Engine.Town.Nobility.DeliverTimber(_player)) return;
        GameDialog.Show(owner, $"목재 {need}통을 넘겼습니다{nl}이제 자택 「보관」에서 보관함을 넓힐 수 있습니다");
        Menu.Pop();
    }

    /// <summary>
    /// 교역소 「투자」 — 소지금을 이 교역소에 맡긴다. 투자한 돈은 1000 닢마다 공적 1 이 되고(모드 「작위」),
    /// 쌓이면 이 도시의 규모가 오른다(모드 「도시 투자 성장」, <see cref="Engine.Town.CityGrowth"/>).
    /// </summary>
    void ITownScreen.Invest()
    {
        var owner = Menu.Window ?? this;

        // 교역소 주인의 물음(「… 투자를 해 준다는 건가?」)은 대본 「마을대사」가 한다 — 줄을 고르면 명령보다 먼저 돈다.

        if (_player.Gold < InvestStep)
        {
            GameDialog.Show(owner, "투자할 돈이 없습니다");
            return;
        }

        long here = _player.InvestedIn(_cityId);
        int scale = _game.CityRows?.ScaleOf(_cityId) ?? 0;
        var gauges = new List<CountDialog.Gauge>
        {
            new("소지금", _player.Gold),
            new("투자액", (int)Math.Min(int.MaxValue, here)),
        };
        if (Engine.Town.Nobility.Enabled) gauges.Add(new("공  적", Engine.Town.Nobility.MeritOf(_game), ""));
        // 도시 투자 성장 — 지금 규모와 다음 규모까지 남은 돈을 함께 보인다.
        if (Engine.Town.CityGrowth.Enabled)
        {
            gauges.Add(new("규  모", scale, ""));
            if (scale < Engine.Town.CityGrowth.MaxScale)
                gauges.Add(new("다음까지", (int)Math.Min(int.MaxValue, Engine.Town.CityGrowth.LeftToNext(_player, scale, _cityId))));
        }
        int want = CountDialog.Ask(owner, "투자한다", "금  액", "닢",
                                   _player.Gold, InvestStep, full: false, [.. gauges]);
        if (want <= 0) return;

        long before = _player.TotalInvested;
        if (!_player.Invest(_cityId, want)) return;
        int gained = Engine.Town.Nobility.Enabled
            ? Engine.Town.Nobility.InvestMeritOf(_player.TotalInvested) - Engine.Town.Nobility.InvestMeritOf(before) : 0;
        var grown = Engine.Town.CityGrowth.Feed(_player, _game.CityRows, _cityId, want);
        GameDialog.Show(owner, $"금화 {want}닢을 {_player.CityName} 교역소에 투자했습니다"
                               + (gained > 0 ? $"{Environment.NewLine}공적이 {gained} 올랐습니다" : "")
                               + (grown.Count > 0 ? $"{Environment.NewLine}{_player.CityName}의 규모가 {grown[^1]}{(grown[^1] is 3 or 6 ? "으로" : "로")} 커졌습니다" : ""));
    }

    /// <summary>투자 수 적기의 한 칸 — 공적 1 이 되는 몫(1000 닢)이다.</summary>
    private const int InvestStep = Engine.Town.Nobility.InvestPerMerit;

    void ITownScreen.Stay() => Stay();

    void ITownScreen.OddJob() => OddJob();
    void ITownScreen.ShowMates() => MateRosterDialog.Show(this, _player, _game.World?.People, _game);

    void ITownScreen.LeaveHeir() => HomeRooms.LeaveHeir();
    void ITownScreen.Succeed() => HomeRooms.Succeed();
    void ITownScreen.Educate() => HomeRooms.Educate();
    void ITownScreen.OpenRestMenu() => Menu.Push(HomeRooms.RestMenu);
    void ITownScreen.OpenSavingsMenu()
    {
        // 소지금도 저금도 없으면 창을 안 연다(0x00460A01).
        if (!HomeRooms.HasMoneyToBank) { GameDialog.Show(this, HomeMenu.NoMoneyAtAll); return; }
        Menu.Push(HomeRooms.SavingsMenu);
    }
    void ITownScreen.OpenStorage() => StorageDialog.Show(Menu.Window ?? this, _player, _game.Items);

    void ITownScreen.ShowEncyclopedia() =>
        EncyclopediaDialog.Show(Menu.Window ?? this, _game);

    void ITownScreen.ShowChronicle() =>
        ChronicleDialog.ShowChronicle(Menu.Window ?? this, _player, _game.Discoveries?.Table, _game.CityName);

    void ITownScreen.Retire()
    {
        if (!HomeRooms.Retire()) return;
        CloseMenu();
        Close();
        if (Owner is WorldMapWindow map) Dispatcher.BeginInvoke(map.ReturnToTitle);
    }

    void ITownScreen.ReadBooks() =>
        Books.Read(Menu.Window ?? this, text => (Owner as WorldMapWindow)?.Say(text));


    bool ITownScreen.IsDrink(string item) => DrinkAt(item) != null;

    void ITownScreen.Drink(string item)
    {
        if (DrinkAt(item) is not { } drink) return;
        Guests.Drink(drink, DrinkNameOf(drink));
    }

    /// <summary>
    /// 도시 그림 창을 연다. 그림을 못 풀면 null 이다 — 그림이 없다고 입항까지 막을 일은 아니다.
    /// </summary>
    /// <remarks>
    /// <b>모달로 띄우지 않는다.</b> 모달이면 같은 앱의 다른 창이 입력을 못 받아 함대 창
    /// 제목 줄(옮기기·닫기)이 죽어 버린다. 배는 부르는 쪽에서 멈춰 두고, 창이 닫히면
    /// <see cref="Window.Closed"/> 로 풀어 준다.
    /// </remarks>
    /// <param name="mapArea">
    /// 지도가 놓인 자리(화면 좌표, WPF 단위). 그 자리를 통째로 덮는다. 비워 두면 그림 크기에
    /// 맞춰 owner 한가운데에 띄운다.
    /// </param>
    public static CityPicView? Open(Window owner, Engine.Game game, int cityId, string cityName,
                                      Rect mapArea = default,
                                      int cityTrack = BgmPlayer.CityTrack,
                                      string culture = "")
    {
        // 그림도 건물 표도 없으면 열지 않는다 — 건물 자리를 모르면 도시 안에서 할 일이 없다.
        if (game.CityPics is not { } pictures || game.Buildings == null) return null;

        var bgra = pictures.TryGetBgra(cityId);
        if (bgra == null) return null;

        var picture = BitmapSource.Create(CityPictures.Width, CityPictures.Height, 96, 96,
                                          PixelFormats.Bgra32, null, bgra, CityPictures.Width * 4);
        picture.Freeze();

        double areaW = mapArea.Width > 0 ? mapArea.Width : owner.ActualWidth;
        double areaH = mapArea.Height > 0 ? mapArea.Height : owner.ActualHeight;

        int uiScale = PickScale(areaW, areaH);
        if (OffscreenTest.Enabled) UI.Testing.OffscreenHarness.Log($"도시 그림 배율 — 창 {uiScale} · 그림 {PictureScale(uiScale, areaW, areaH):0.##} (자리 {areaW:0}x{areaH:0})");
        var dlg = new CityPicView(game, cityName, picture, uiScale, PictureScale(uiScale, areaW, areaH), cityId,
                                    mapArea, cityTrack, culture)
        {
            Owner = owner,
        };
        dlg.Show();
        // 닫을 때 초점이 앱 밖으로 새지 않게 붙든다.
        FocusWatch.KeepInApp(dlg);
        // 초점이 어디로 가는지 보려고 둔 진단(FocusWatch). 다 잡고 나면 지운다.
        dlg.Closed += (_, _) => FocusWatch.After("도시그림창 닫힘");
        dlg.Deactivated += (_, _) => FocusWatch.After("도시그림창 초점 잃음");
        return dlg;
    }

    /// <summary>
    /// 모드 「도시 그림 업스케일링」이면 그림 칸을 네 배로 키운 그림으로 갈아 끼운다(<see cref="CityUpscale"/>). 아직 없으면
    /// 줄 맨 앞에서 만들게 하고, 다 되면 — 창이 아직 떠 있으면 — 그때 갈아 끼운다. 그동안은 도트 그림 그대로다.
    /// </summary>
    private void Upscaled(Image target, BitmapSource dots, int width, int height)
    {
        if (!GameSettings.CityPicUpscale) return;
        var px = new uint[width * height];
        dots.CopyPixels(px, width * 4, 0);
        void Use(BitmapSource hd)
        {
            target.Source = hd;
            RenderOptions.SetBitmapScalingMode(target, BitmapScalingMode.HighQuality);
        }
        if (CityUpscale.TryLoad(px, width, height) is { } ready) { Use(ready); return; }
        CityUpscale.Request(px, width, height, hd => Dispatcher.BeginInvoke(() => { if (IsVisible) Use(hd); }));
    }

    /// <summary>
    /// 그림 배율. 원본처럼 지도의 반쯤을 덮는 크기로 잡는다(자리가 좁아도 1배는 쓴다). 쪽지 · 명령 창 · 도시 안 창도 이 배율이다.
    /// </summary>
    private static int PickScale(double areaWidth, double areaHeight)
    {
        int scale = (int)Math.Min(areaWidth * 0.6 / CityPictures.Width,
                                  areaHeight * 0.7 / CityPictures.Height);
        return Math.Max(1, Math.Min(scale, 4));
    }

    /// <summary>
    /// 도시 그림만의 배율 — 모드 「도시 그림 크게」면 <paramref name="uiScale"/> 에 고른 배율을 곱하되 금테까지 지도 자리의 95% 를
    /// 넘지 않게 줄인다. 정수배가 아니면 도트가 고르지 않게 늘어나는데, 「도시 그림 업스케일링」을 함께 켜면 매끈하다.
    /// </summary>
    private static double PictureScale(int uiScale, double areaWidth, double areaHeight)
    {
        if (!GameSettings.CityPicLarge) return uiScale;
        double fit = Math.Min(areaWidth * 0.95 / CityFrame.Width, areaHeight * 0.95 / CityFrame.Height);
        return Math.Max(uiScale, Math.Min(uiScale * GameSettings.CityPicZoom, fit));
    }
}
