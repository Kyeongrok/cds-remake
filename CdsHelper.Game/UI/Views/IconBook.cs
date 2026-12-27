using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 직접 그린 작은 아이콘 모음 — 쓰고 있는 것과 고르다 만 시안을 함께 둔다(요청). 개발 창 「아이콘」 탭이 늘어놓는다.
/// </summary>
/// <remarks>칸은 38x30 이다. 새로 그리면 여기에 더하고, 바꾸면 예전 것도 지우지 않고 뒤에 남긴다.</remarks>
internal static class IconBook
{
    public const double Width = 38, Height = 30;

    /// <summary>한 획 — 길 · 칠(없으면 null) · 테두리(없으면 null) · 굵기. 색은 RRGGBB.</summary>
    public sealed record Stroke(string Path, string? Fill, string? Line, double Thick);

    /// <param name="Tilt">기울인 각도(도).</param>
    /// <param name="Picture"><c>asset/ui/icon/</c> 의 그림 — 있으면 획 대신 이것을 칸에 맞춰 놓는다.</param>
    public sealed record Icon(string Name, string Note, double Tilt, Stroke[] Strokes, string? Picture = null, double Size = 1);

    public static readonly Icon[] All =
    [
        // 원본 아이템 그림(ITEM.CDS)에서 오린 것 — 선으로 그린 것은 만화 같아 게임의 어두운 유화 톤과 안 어울렸다(요청).
        new("원본 글 쪽", "지금 「계약 (Q)」 단추 — 원본 책의 글씨 적힌 쪽 그대로, 단추 테의 갈색으로 두르고 살짝 기울였다", 10, [], "contract-page.png", 0.81),
        new("가죽 책", "지금 계약 창의 「힌트 (H)」 — 원본 책 그림", 0, [], "hint-book.png"),
        new("도트 두루마리", "예전 단추(그린 티가 나 바꿈) — 게임 단추의 색 다섯만 쓴 도트 그림", 0, [], "contract-pixel.png"),
        new("계약 두루마리", "예전 단추(색이 많고 가장자리가 곧아 바꿈) — 원본 책의 글씨 종이에 말린 끝과 밀랍 봉인", 0, [], "contract-deed.png"),
        new("낡은 양피지", "예전 단추 — 지도 그림이라 계약에 안 맞아 바꿈", 0, [], "contract-scroll.png"),
        new("양피지 두루마리", "예전 단추 — 게임 톤보다 밝아 바꿈", -12,
        [
            new("M 9,6 L 30,6 L 29.2,10 L 30.4,13 L 29.4,17 L 30.2,20 L 29.6,24 L 9.4,24 L 8.6,20.5 L 9.8,17 L 8.4,13.5 L 9.6,10 Z", "E3C48D", "3A1C14", 1.4),
            new("M 10.2,8.6 L 28.8,8.6 L 28.8,10.4 L 10.4,10.4 Z", "A87B42", null, 0),
            new("M 13.5,13.6 C 15,12.8 16.5,14.4 18,13.6 S 21,12.8 22.5,13.6 S 24.5,14.2 25.5,13.6 M 13.5,17.4 C 15,16.6 16.5,18.2 18,17.4 S 21,16.6 22.5,17.4", null, "8A5A32", 1.2),
            new("M 6,1.5 L 32,1.5 A 2.4,3.7 0 0 1 32,8.9 L 6,8.9 A 2.4,3.7 0 0 1 6,1.5 Z", "C99F62", "3A1C14", 1.4),
            new("M 8,3.6 L 29,3.6", null, "F0DBAE", 1.3),
            new("M 32,1.5 A 2.4,3.7 0 0 1 32,8.9 A 2.4,3.7 0 0 1 32,1.5 Z", "F0DBAE", "3A1C14", 1.2),
            new("M 32,3.6 A 1,1.7 0 0 1 32,7", null, "3A1C14", 1),
            new("M 6,21.3 L 32,21.3 A 2.4,3.7 0 0 1 32,28.7 L 6,28.7 A 2.4,3.7 0 0 1 6,21.3 Z", "C99F62", "3A1C14", 1.4),
            new("M 8,23.4 L 29,23.4", null, "F0DBAE", 1.3),
            new("M 32,21.3 A 2.4,3.7 0 0 1 32,28.7 A 2.4,3.7 0 0 1 32,21.3 Z", "F0DBAE", "3A1C14", 1.2),
            new("M 32,23.4 A 1,1.7 0 0 1 32,26.8", null, "3A1C14", 1),
        ]),
        new("표지 있는 책", "예전 힌트 아이콘", 0,
        [
            new("M 1.5,8 L 1.5,27.5 C 8,25.5 15,25.5 19,28.5 C 23,25.5 30,25.5 36.5,27.5 L 36.5,8 Z", "8A5A32", "3A1C14", 1.4),
            new("M 19,6 C 15,2 9,2 4,4 L 4,23.5 C 9,21.5 15,21.5 19,25.5 C 23,21.5 29,21.5 34,23.5 L 34,4 C 29,2 23,2 19,6 Z", "F0E2BE", "3A1C14", 1.4),
            new("M 19,6 L 19,25.5", null, "3A1C14", 1.3),
            new("M 7.5,9 C 10,8.2 13,8.5 15.5,10 M 7.5,13 C 10,12.2 13,12.5 15.5,14 M 7.5,17 C 10,16.2 13,16.5 15.5,18 M 30.5,9 C 28,8.2 25,8.5 22.5,10 M 30.5,13 C 28,12.2 25,12.5 22.5,14 M 30.5,17 C 28,16.2 25,16.5 22.5,18", null, "8A5A32", 1.3),
        ]),
        new("양피지 두루마리(바로)", "시안", 0,
        [
            new("M 9,6 L 30,6 L 29.2,10 L 30.4,13 L 29.4,17 L 30.2,20 L 29.6,24 L 9.4,24 L 8.6,20.5 L 9.8,17 L 8.4,13.5 L 9.6,10 Z", "E3C48D", "3A1C14", 1.4),
            new("M 10.2,8.6 L 28.8,8.6 L 28.8,10.4 L 10.4,10.4 Z", "A87B42", null, 0),
            new("M 13.5,13.6 C 15,12.8 16.5,14.4 18,13.6 S 21,12.8 22.5,13.6 S 24.5,14.2 25.5,13.6 M 13.5,17.4 C 15,16.6 16.5,18.2 18,17.4 S 21,16.6 22.5,17.4", null, "8A5A32", 1.2),
            new("M 6,1.5 L 32,1.5 A 2.4,3.7 0 0 1 32,8.9 L 6,8.9 A 2.4,3.7 0 0 1 6,1.5 Z", "C99F62", "3A1C14", 1.4),
            new("M 8,3.6 L 29,3.6", null, "F0DBAE", 1.3),
            new("M 32,1.5 A 2.4,3.7 0 0 1 32,8.9 A 2.4,3.7 0 0 1 32,1.5 Z", "F0DBAE", "3A1C14", 1.2),
            new("M 32,3.6 A 1,1.7 0 0 1 32,7", null, "3A1C14", 1),
            new("M 6,21.3 L 32,21.3 A 2.4,3.7 0 0 1 32,28.7 L 6,28.7 A 2.4,3.7 0 0 1 6,21.3 Z", "C99F62", "3A1C14", 1.4),
            new("M 8,23.4 L 29,23.4", null, "F0DBAE", 1.3),
            new("M 32,21.3 A 2.4,3.7 0 0 1 32,28.7 A 2.4,3.7 0 0 1 32,21.3 Z", "F0DBAE", "3A1C14", 1.2),
            new("M 32,23.4 A 1,1.7 0 0 1 32,26.8", null, "3A1C14", 1),
        ]),
        new("양옆으로 펼친 양피지", "시안", 0,
        [
            new("M 8,6 C 14,8.5 24,3.5 30,6 L 30,24 C 24,21.5 14,26.5 8,24 Z", "E3C48D", "3A1C14", 1.4),
            new("M 11,9 L 12.8,9 L 12.8,23.5 L 11,23.5 Z", "A87B42", null, 0),
            new("M 15.5,11 C 18,11.4 21,9.8 24,10 M 15.5,14.8 C 18,15.2 21,13.6 24,13.8 M 15.5,18.6 C 17.5,18.9 19,18.2 21,17.8", null, "8A5A32", 1.2),
            new("M 3,4.5 A 3.9,2.3 0 0 1 10.8,4.5 L 10.8,25.5 A 3.9,2.3 0 0 1 3,25.5 Z", "C99F62", "3A1C14", 1.4),
            new("M 5.2,8 L 5.2,24", null, "F0DBAE", 1.3),
            new("M 3,4.5 A 3.9,2.3 0 0 1 10.8,4.5 A 3.9,2.3 0 0 1 3,4.5 Z", "F0DBAE", "3A1C14", 1.2),
            new("M 5.2,4.7 A 1.7,0.9 0 0 0 8.6,4.5", null, "3A1C14", 1),
            new("M 27.2,4.5 A 3.9,2.3 0 0 1 35,4.5 L 35,25.5 A 3.9,2.3 0 0 1 27.2,25.5 Z", "C99F62", "3A1C14", 1.4),
            new("M 29.4,8 L 29.4,24", null, "F0DBAE", 1.3),
            new("M 27.2,4.5 A 3.9,2.3 0 0 1 35,4.5 A 3.9,2.3 0 0 1 27.2,4.5 Z", "F0DBAE", "3A1C14", 1.2),
            new("M 29.4,4.7 A 1.7,0.9 0 0 0 32.8,4.5", null, "3A1C14", 1),
        ]),
        new("양옆으로 펼친 양피지(기울임)", "시안", 12,
        [
            new("M 8,6 C 14,8.5 24,3.5 30,6 L 30,24 C 24,21.5 14,26.5 8,24 Z", "E3C48D", "3A1C14", 1.4),
            new("M 11,9 L 12.8,9 L 12.8,23.5 L 11,23.5 Z", "A87B42", null, 0),
            new("M 15.5,11 C 18,11.4 21,9.8 24,10 M 15.5,14.8 C 18,15.2 21,13.6 24,13.8 M 15.5,18.6 C 17.5,18.9 19,18.2 21,17.8", null, "8A5A32", 1.2),
            new("M 3,4.5 A 3.9,2.3 0 0 1 10.8,4.5 L 10.8,25.5 A 3.9,2.3 0 0 1 3,25.5 Z", "C99F62", "3A1C14", 1.4),
            new("M 5.2,8 L 5.2,24", null, "F0DBAE", 1.3),
            new("M 3,4.5 A 3.9,2.3 0 0 1 10.8,4.5 A 3.9,2.3 0 0 1 3,4.5 Z", "F0DBAE", "3A1C14", 1.2),
            new("M 5.2,4.7 A 1.7,0.9 0 0 0 8.6,4.5", null, "3A1C14", 1),
            new("M 27.2,4.5 A 3.9,2.3 0 0 1 35,4.5 L 35,25.5 A 3.9,2.3 0 0 1 27.2,25.5 Z", "C99F62", "3A1C14", 1.4),
            new("M 29.4,8 L 29.4,24", null, "F0DBAE", 1.3),
            new("M 27.2,4.5 A 3.9,2.3 0 0 1 35,4.5 A 3.9,2.3 0 0 1 27.2,4.5 Z", "F0DBAE", "3A1C14", 1.2),
            new("M 29.4,4.7 A 1.7,0.9 0 0 0 32.8,4.5", null, "3A1C14", 1),
        ]),
        new("말린 문서", "예전 단추 — 일반 문서 같아 바꿈", -10,
        [
            new("M 10,2 L 31,2 A 3.2,3.2 0 0 1 34.2,5.2 L 34.2,8.5 L 28,8.5 L 28,24.8 A 3.2,3.2 0 0 1 24.8,28 L 6,28 A 3.2,3.2 0 0 1 3,24.8 L 3,22 L 7,22 L 7,5 A 3,3 0 0 1 10,2 Z", "F0E2BE", "3A1C14", 1.5),
            new("M 31,2 A 3.1,3.1 0 0 0 28,5 L 28,8.5 L 34.2,8.5 L 34.2,5.2 A 3.2,3.2 0 0 0 31,2 Z", "D9BF8C", "3A1C14", 1.5),
            new("M 3,22 L 22,22 L 22,25 A 3,3 0 0 0 25,28 L 6,28 A 3.1,3.1 0 0 1 3,24.8 Z", "D9BF8C", "3A1C14", 1.5),
            new("M 11,9 L 24,9 M 11,13 L 24,13 M 11,17 L 20,17", null, "8A5A32", 1.4),
        ]),
        new("붉은 끈 두루마리", "예전 단추", -28,
        [
            new("M 4,9 L 33,9 A 3,6 0 0 1 33,21 L 4,21 A 3,6 0 0 1 4,9 Z", "F0E2BE", "3A1C14", 1.5),
            new("M 33,9 A 3,6 0 0 1 33,21 A 3,6 0 0 1 33,9 Z", "D9BF8C", "3A1C14", 1.5),
            new("M 16,9 L 21,9 A 3,6 0 0 1 21,21 L 16,21 A 3,6 0 0 0 16,9 Z", "A82A22", "3A1C14", 1.2),
        ]),
        new("갈색 끈 두루마리", "시안", -28,
        [
            new("M 4,9 L 33,9 A 3,6 0 0 1 33,21 L 4,21 A 3,6 0 0 1 4,9 Z", "F0E2BE", "3A1C14", 1.5),
            new("M 33,9 A 3,6 0 0 1 33,21 A 3,6 0 0 1 33,9 Z", "D9BF8C", "3A1C14", 1.5),
            new("M 33,12.5 A 1.4,2.8 0 0 1 33,18", null, "3A1C14", 1.1),
            new("M 4,14 L 14,14 M 23,14 L 30,14", null, "D9BF8C", 1.2),
            new("M 16,9 L 21,9 A 3,6 0 0 1 21,21 L 16,21 A 3,6 0 0 0 16,9 Z", "8A5A32", "3A1C14", 1.2),
        ]),
        new("봉인한 문서", "시안 — 붉은 동그라미가 어색해 버림", 0,
        [
            new("M 8,5 L 30,5 L 30,25 L 8,25 Z", "F0E2BE", "3A1C14", 1.6),
            new("M 6,2 A 3,3 0 0 0 6,8 L 32,8 A 3,3 0 0 0 32,2 Z", "CFB582", "3A1C14", 1.6),
            new("M 6,22 A 3,3 0 0 0 6,28 L 32,28 A 3,3 0 0 0 32,22 Z", "CFB582", "3A1C14", 1.6),
            new("M 19,10.5 A 4.5,4.5 0 1 1 18.99,10.5 Z", "A82A22", "3A1C14", 1.3),
        ]),
        new("글줄 문서", "시안", 0,
        [
            new("M 9,6 L 29,6 L 29,24 L 9,24 Z", "F0E2BE", "3A1C14", 1.5),
            new("M 13,12 L 25,12 M 13,15 L 25,15 M 13,18 L 21,18", null, "8A5A32", 1.3),
            new("M 7,2 L 31,2 A 2.8,3 0 0 1 31,8 L 7,8 A 2.8,3 0 0 1 7,2 Z", "D9BF8C", "3A1C14", 1.5),
            new("M 7,22 L 31,22 A 2.8,3 0 0 1 31,28 L 7,28 A 2.8,3 0 0 1 7,22 Z", "D9BF8C", "3A1C14", 1.5),
        ]),
        new("작은 문서", "맨 처음 단추 그림", 0,
        [
            new("M 11.5,7 L 26.5,7 L 26.5,23 L 11.5,23 Z", "EAD8AE", "5A381C", 1),
            new("M 11.5,4.5 L 26.5,4.5 A 2.5,2.5 0 0 1 26.5,9.5 L 11.5,9.5 A 2.5,2.5 0 0 1 11.5,4.5 Z", "C9A96A", "5A381C", 1),
            new("M 11.5,20.5 L 26.5,20.5 A 2.5,2.5 0 0 1 26.5,25.5 L 11.5,25.5 A 2.5,2.5 0 0 1 11.5,20.5 Z", "C9A96A", "5A381C", 1),
            new("M 14.5,12.2 L 23.5,12.2 M 14.5,15 L 23.5,15 M 14.5,17.8 L 20.5,17.8", null, "5A381C", 1.4),
        ]),
        new("펼친 책", "시안", 0,
        [
            new("M 19,7 C 15,3 8,3 3,5 L 3,24 C 8,22 15,22 19,26 C 23,22 30,22 35,24 L 35,5 C 30,3 23,3 19,7 Z", "F0E2BE", "3A1C14", 1.5),
            new("M 19,7 L 19,26", null, "3A1C14", 1.4),
            new("M 7,9.5 C 10,8.7 13,9 15.5,10.5 M 7,13.5 C 10,12.7 13,13 15.5,14.5 M 7,17.5 C 10,16.7 13,17 15.5,18.5 M 31,9.5 C 28,8.7 25,9 22.5,10.5 M 31,13.5 C 28,12.7 25,13 22.5,14.5 M 31,17.5 C 28,16.7 25,17 22.5,18.5", null, "8A5A32", 1.3),
        ]),
    ];

    /// <summary>「계약 (Q)」 단추가 쓰는 것.</summary>
    public static Icon Scroll => All[0];

    /// <summary>계약 창의 「힌트 (H)」가 쓰는 것.</summary>
    public static Icon Book => All[1];

    /// <summary>아이콘을 그린다. <paramref name="scale"/> 배로 키운다.</summary>
    public static Canvas Draw(Icon icon, double scale = 1)
    {
        if (icon.Picture is { } file)
        {
            var image = new Image { Width = Width * scale, Height = Height * scale, Stretch = Stretch.Uniform, Source = Load(file),
                // 칸은 그대로 두고 그림만 가운데에서 기울이고 줄인다 — 단추 자리가 안 흔들린다.
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new TransformGroup { Children = { new ScaleTransform(icon.Size, icon.Size), new RotateTransform(icon.Tilt) } },
            };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            return new Canvas { Width = Width * scale, Height = Height * scale, RenderTransformOrigin = new Point(0.5, 0.5), Children = { image } };
        }
        var turn = new TransformGroup { Children = { new RotateTransform(icon.Tilt, Width / 2, Height / 2), new ScaleTransform(scale, scale) } };
        var inner = new Canvas { RenderTransform = turn };
        foreach (var s in icon.Strokes)
            inner.Children.Add(new Path
            {
                Data = Geometry.Parse(s.Path), Fill = Ink(s.Fill), Stroke = Ink(s.Line), StrokeThickness = s.Thick, StrokeLineJoin = PenLineJoin.Round,
            });
        return new Canvas { Width = Width * scale, Height = Height * scale, RenderTransformOrigin = new Point(0.5, 0.5), Children = { inner } };
    }

    private static readonly Dictionary<string, ImageSource?> Loaded = [];

    /// <summary>그림을 읽는다. 없으면 null — 빈 칸이 된다.</summary>
    private static ImageSource? Load(string file)
    {
        if (Loaded.TryGetValue(file, out var had)) return had;
        string path = System.IO.Path.Combine(AppContext.BaseDirectory, "asset", "ui", "icon", file);
        if (!System.IO.File.Exists(path)) return Loaded[file] = null;
        var picture = new System.Windows.Media.Imaging.BitmapImage();
        picture.BeginInit();
        picture.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
        picture.UriSource = new Uri(path);
        picture.EndInit();
        picture.Freeze();
        return Loaded[file] = picture;
    }

    private static Brush? Ink(string? rgb)
    {
        if (rgb == null) return null;
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#" + rgb));
        b.Freeze();
        return b;
    }
}
