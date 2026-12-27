using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CdsHelper.Game.Local.Helpers;
using CdsHelper.Support.Local.Models;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 후원자 상세 창 — 「스폰서 일람」에서 한 줄을 고르면 뜬다.
/// </summary>
/// <remarks>
/// 원본의 <c>0x004703A0</c>(창) · <c>0x0046FE??~0x00470230</c>(그리기) 를 옮겼다. 창은
/// <b>464 x 232</b> 이고 줄 자리가 코드에 그대로 박혀 있어 그 좌표를 그대로 쓴다.
/// <code>
///   ( 96,   8)  "이름  %s"
///   ( 96,  24)  "국적  %s"        나라 표 0x004CA370
///   ( 96,  40)  "도시  %s"
///   ( 96,  56)  "직업  %-10s 권력  %s"
///   ( 96,  72)  "친밀도 %4d       %s"      끝의 %s 는 파산이면 "파산"
///   ( 40, 112)  "발견물의 취향"
///   ( 40 + 96*(i/2), 136 + 16*(i%2))  갈래 이름 여덟 칸 — 취향인 것만 찍는다
///   (400, 192)  [취소]  48 x 24
/// </code>
/// 직업 이름은 표 <c>0x00560AA8</c>[14~21], 권력은 <c>0x00560F50</c>[(권력값-1)/20] 로
/// <c>E·D·C·B·A</c>, 갈래 이름은 <c>0x00560C60</c>[8] 이다. 갈래 차례는 힌트·발견물 표와
/// 같다(<see cref="Patron.Likes"/>).
///
/// 친밀도는 부르는 쪽이 준 값(후원자 객체 <c>+0x20</c>, 새 판 0)을 찍는다.
/// <b>「파산」은 원본에서도 안 뜬다</b> — 창(<c>0x004700A3</c>)은 객체 <c>+0x28</c> 의 비트 12 를 보지만
/// (<c>0x004ADAE0(0xC)</c>), 그 낱말의 비트를 세우는 <c>0x004ADAA0</c> 은 13 · 14 · 15 로만 불리고 달리 쓰는 곳은
/// 세이브 되읽기(<c>0x004AD97C</c>)뿐이라 비트 12 는 늘 꺼져 있다. 그래서 안 찍는다.
///
/// 정보 등급이 「상세」면 취향 밑에 원본이 감춰 둔 값(<see cref="Secrets"/>)을 더 찍고 그만큼 창을 늘린다(요청).
/// </remarks>
public sealed class PatronInfoDialog : GameWindow
{
    /// <summary>화면 바탕 — 인물정보·힌트정보와 같은 강청색 <c>#5C6F93</c> 이다(원본 갈무리).</summary>
    private static readonly Brush Back = GameUi.InfoBack;

    /// <summary>테를 두르는 짙은 선.</summary>
    private static readonly Brush Line = GameUi.InfoLine;

    /// <summary>글꼴 조각을 못 읽었을 때 물러설 글씨색. 강청색 판은 검은 글씨다.</summary>
    private static readonly Brush Ink = Brushes.Black;

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    /// <summary>창 크기. 원본 것 그대로다.</summary>
    private const double BoardWidth = 464, BoardHeight = 232;

    /// <summary>줄이 놓이는 왼쪽 끝과 줄 사이.</summary>
    private const double LineX = 96, LineTop = 8, LineGap = 16;

    /// <summary>취향 격자 — 왼쪽 끝, 칸 사이, 첫 줄, 줄 사이.</summary>
    private const double LikeX = 40, LikeStepX = 96, LikeY = 136, LikeStepY = 16;

    /// <summary>갈래 이름. 게임 표 <c>0x00560C60</c> 그대로다.</summary>
    private static readonly string[] Categories =
        ["지리", "역사", "보물", "종교", "교역품", "미신", "생물", "민족"];

    /// <summary>그 후원자가 좋아하는 갈래를 한 줄로 — 「지리 · 보물」. 스폰서 일람이 이름 아래에 단다.</summary>
    /// <remarks>
    /// 낱말마다 번역해 잇는다 — 이은 줄을 통째로 맡기면 넷 넘는 줄은 번역표에 없어 한국어로 남고,
    /// 셋 이하는 띄어 쓴 이름처럼 「地理＝交易品＝生物」로 이어졌다.
    /// </remarks>
    public static string LikesText(Patron patron) =>
        string.Join(" ", Categories.Where((_, i) => patron.Likes(i)).Select(Lang.T));

    /// <summary>초상화가 놓이는 자리. 글줄이 <see cref="LineX"/> 에서 시작하니 그 앞이다.</summary>
    private const double FaceX = 8, FaceY = 8;

    /// <summary>정보 등급 「상세」에서만 보이는 값 — 원본 화면에는 안 나온다.</summary>
    /// <param name="Eye">안목. 이야기의 등급을 알아보는 눈이다.</param>
    /// <param name="Generosity">인심. 보고 평가와 모조품 판별이 갈린다. 플레이어와의 친밀도와는 딴 값이다.</param>
    /// <param name="MeetFame">설득하러 갔을 때 집사가 그냥 들여보내 주는 명성.</param>
    /// <param name="Wealth">재력(닢).</param>
    /// <param name="Purse">지갑에 지금 남은 돈(닢).</param>
    /// <param name="Languages">하는 말 이름들.</param>
    /// <param name="Grade">자금을 내줄 수 있는 이야기의 가장 높은 등급(1~5).</param>
    /// <param name="Reign">재임 해 — 「1495 ~ 1506」.</param>
    /// <param name="ReignYear">재임 몇 년째인지. 자리에 없으면 0.</param>
    /// <param name="Building">앉는 건물 이름.</param>
    /// <param name="Before">같은 자리의 앞사람. 없으면 빈 글.</param>
    /// <param name="After">같은 자리의 뒷사람. 없으면 빈 글.</param>
    /// <param name="Zodiac">별자리 · <paramref name="Blood"/> 혈액형 — 제독과의 성미가 여기서 갈린다.</param>
    public sealed record Secrets(int Eye, int Generosity, int MeetFame, int Wealth, int Purse,
                                 IReadOnlyList<string> Languages, int Grade, string Reign, int ReignYear,
                                 string Building, string Before, string After, string Zodiac, string Blood);

    /// <summary>상세 값의 첫 줄 자리 · 둘째 칸 자리 · 언어 줄 하나에 드는 칸 수.</summary>
    private const double SecretY = 184, SecretX2 = 248;
    private const int LanguageCells = 40;

    private PatronInfoDialog(Patron patron, string name, string job, int closeness,
                             int face, bool female, string gameDirectory, Secrets? secrets)
    {
        Title = "후원자 정보";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = Back;

        // 상세 값이 들어갈 줄 수만큼 창을 늘린다 — 언어가 많은 후원자는 언어 줄이 두셋이 된다.
        var tongues = secrets == null ? [] : LanguageLines(secrets.Languages);
        double height = secrets == null ? BoardHeight : SecretY + LineGap * (8 + tongues.Count) + 48;
        var board = new Canvas { Width = BoardWidth, Height = height };

        if (Portrait(face, female, gameDirectory) is { } portrait)
        {
            Canvas.SetLeft(portrait, FaceX);
            Canvas.SetTop(portrait, FaceY);
            board.Children.Add(portrait);
        }

        Put(board, LineX, LineTop + LineGap * 0, $"이름  {name}");
        // 「명」 한 글자는 일본어 표에서 「名」이라 나라 이름으로 풀어 적는다.
        Put(board, LineX, LineTop + LineGap * 1, $"국적  {(patron.Nationality == "명" ? "명나라" : patron.Nationality)}");
        Put(board, LineX, LineTop + LineGap * 2, $"도시  {patron.City}");
        Put(board, LineX, LineTop + LineGap * 3, $"직업  {Pad(job, 10)} 권력  {patron.Power}");
        Put(board, LineX, LineTop + LineGap * 4, $"친밀도 {closeness,4}");

        Put(board, LikeX, 112, "발견물의 취향");
        for (int i = 0; i < Categories.Length; i++)
        {
            if (!patron.Likes(i)) continue;
            Put(board, LikeX + LikeStepX * (i / 2), LikeY + LikeStepY * (i % 2), Categories[i]);
        }

        if (secrets is { } s)
        {
            Put(board, LikeX, SecretY, "상세 정보");
            double y = SecretY + LineGap;
            Put(board, LikeX, y, $"{Lang.T("안목")}  {s.Eye}");
            Put(board, SecretX2, y, $"{Lang.T("인심")}  {s.Generosity}");
            y += LineGap;
            Put(board, LikeX, y, $"{Lang.T("재력")}  {s.Wealth}");
            Put(board, SecretX2, y, $"{Lang.T("남은 자금")}  {s.Purse}");
            y += LineGap;
            Put(board, LikeX, y, $"{Lang.T("필요 명성")}  {s.MeetFame}");
            Put(board, SecretX2, y, $"{Lang.T("이야기 등급")}  ~ {s.Grade}");
            y += LineGap;
            Put(board, LikeX, y, $"{Lang.T("재임")}  {s.Reign}"
                                 + (s.ReignYear > 0 ? "  " + string.Format(Lang.T("{0}년째"), s.ReignYear) : ""));
            Put(board, SecretX2, y, $"{Lang.T("건물")}  {Lang.T(s.Building)}");
            y += LineGap;
            Put(board, LikeX, y, $"{Lang.T("전임")}  {Lang.T(s.Before.Length > 0 ? s.Before : "없음")}");
            Put(board, SecretX2, y, $"{Lang.T("후임")}  {Lang.T(s.After.Length > 0 ? s.After : "없음")}");
            y += LineGap;
            Put(board, LikeX, y, $"{Lang.T("별자리")}  {Lang.T(s.Zodiac)}");
            Put(board, SecretX2, y, $"{Lang.T("혈액형")}  {s.Blood}");
            string head = Lang.T("언어") + "  ";
            for (int i = 0; i < tongues.Count; i++)
                Put(board, LikeX, y + LineGap * (i + 1),
                    (i == 0 ? head : new string(' ', GameUi.Cells(head))) + tongues[i]);
        }

        var cancel = new GameButton("취소", Close);
        // 오른쪽 끝(386 + 48 = 434)에 맞춘다 — 왼쪽 끝을 박으면 일본어 「キャンセル」처럼 긴 이름이 창 밖으로 삐져나간다.
        Canvas.SetRight(cancel, BoardWidth - 434);
        Canvas.SetTop(cancel, height - 44);
        board.Children.Add(cancel);

        var frame = GameUi.InfoFrame(board, Back, Line);
        GameUi.EnableDrag(this, frame);
        Content = frame;

        KeyDown += (_, e) => { if (e.Key is Key.Escape or Key.Enter) Close(); };
        MouseRightButtonUp += (_, _) => Close();
    }

    /// <summary>
    /// 왼쪽 초상화. 얼굴 번호가 없거나 그림을 못 읽으면 안 세운다.
    /// </summary>
    /// <remarks>
    /// 얼굴 번호는 후원자 표 <c>+0x04</c> 다(<see cref="SponsorTable.Sponsor.Face"/>).
    /// 여자 후원자는 <c>FEMALE.CDS</c> 를 본다.
    /// </remarks>
    private static UIElement? Portrait(int face, bool female, string gameDirectory)
    {
        if (face < 0) return null;
        if (Portraits.Open(gameDirectory)?.TryGetBgra(face, female) is not { } px) return null;

        var bmp = Portraits.Bitmap(px);
        bmp.Freeze();

        var image = new Image { Source = bmp, Width = Portraits.Width, Height = Portraits.Height };
        RenderOptions.SetBitmapScalingMode(image, Portraits.Scaling(image.Source));
        RenderOptions.SetEdgeMode(image, EdgeMode.Aliased);

        return new Border
        {
            BorderBrush = Line,
            BorderThickness = new Thickness(2),
            Child = image,
        };
    }

    /// <summary>언어 이름을 한 줄에 들어가는 만큼씩 끊어 잇는다. 없으면 「없음」 한 줄이다.</summary>
    private static List<string> LanguageLines(IReadOnlyList<string> languages)
    {
        var lines = new List<string>();
        foreach (string word in languages.Select(Lang.T))
        {
            if (lines.Count > 0 && GameUi.Cells(lines[^1]) + 1 + GameUi.Cells(word) <= LanguageCells) lines[^1] += " " + word;
            else lines.Add(word);
        }
        if (lines.Count == 0) lines.Add(Lang.T("없음"));
        return lines;
    }

    /// <summary>원본의 <c>%-10s</c> 처럼 바이트로 세어 채운다.</summary>
    private static string Pad(string text, int width) => GameUi.Pad(text, width);

    /// <summary>강청색 판 위 그 자리에 검은 글씨를 얹는다.</summary>
    private static void Put(Canvas board, double x, double y, string text)
    {
        var label = new GameUi.GameLabel(GameFont.BlackColor)
        {
            Text = text,
            FallbackBrush = Ink,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        Canvas.SetLeft(label, x);
        Canvas.SetTop(label, y);
        board.Children.Add(label);
    }

    /// <summary>후원자 상세 창을 연다.</summary>
    /// <param name="name">화면에 낼 이름. 게임 표 이름(가운뎃점)이 있으면 그것을 준다.</param>
    /// <param name="job">직업 이름. 게임 표에서 온 것이면 그것을 준다.</param>
    /// <param name="closeness">
    /// 친밀도(0~100). 원본은 후원자 객체 <c>+0x20</c> 에 들고 <b>0 에서 시작한다</b> —
    /// 발견물을 보고할 때마다 움직인다(<c>0x004111D0</c>,
    /// <see cref="Engine.Town.Palace.ClosenessFor"/>).
    /// </param>
    /// <param name="face">얼굴 번호. 모르면 −1 이고 그때는 초상화를 안 세운다.</param>
    /// <param name="female">여자 후원자인지 — 얼굴 벌이 갈린다.</param>
    /// <param name="gameDirectory">얼굴을 못 찾았을 때 물러설 게임 폴더.</param>
    /// <param name="secrets">정보 등급 「상세」에서 더 보일 값. null 이면 원본 창 그대로다.</param>
    public static void Show(Window owner, Patron patron, string? name = null, string? job = null,
                            int closeness = 0, int face = -1, bool female = false,
                            string gameDirectory = "", Secrets? secrets = null) =>
        new PatronInfoDialog(patron,
                             string.IsNullOrEmpty(name) ? patron.Name : name,
                             string.IsNullOrEmpty(job) ? patron.Occupation : job,
                             closeness, face, female, gameDirectory, secrets)
        { Owner = owner }.ShowDialog();
}
