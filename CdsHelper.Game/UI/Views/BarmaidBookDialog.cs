using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CdsHelper.Game.Engine.Town;
using CdsHelper.Game.Local.Helpers;
using CdsHelper.Support.Local.Models;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 낯을 튼 여급들 — 어느 마을 누구고, 궁합은 맞는지, 얼마나 친해졌는지.
/// </summary>
/// <remarks>
/// 게임에는 없는 창이다. 여급이 127명이고 마을마다 해가 가며 갈리는 데다
/// (<see cref="BarmaidTable"/>), <b>궁합은 초상화 번호 하나로 갈리는데</b> 화면에서는
/// 그것을 볼 길이 없어서 둔다.
///
/// <b>한잔 산 사람만 나온다</b> — 친밀도가 0 이면 아직 이름도 모르는 사이다.
///
/// 얼굴은 바꿀 수 있다 — 「얼굴 바꾸기」가 초상화 더하기 창(<see cref="PortraitAddDialog"/>)을 여자 벌로 열고, 넣은 얼굴을
/// <see cref="BarmaidEdits"/> 에 씌운다. 술집에서도 그 얼굴로 나온다. 궁합 코드는 그대로다.
/// </remarks>
public sealed class BarmaidBookDialog : GameWindow
{
    private readonly Engine.Game _game;

    private BarmaidBookDialog(Engine.Game game)
    {
        _game = game;
        Title = "여급 수첩";
        // 모드 창과 같은 결(요청) — 테두리 없는 창 · 게임 제목 띠 · 밤색 판 · 테두리 · 어두운 스크롤바 · 아래 「닫기」 띠 단추.
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = GameUi.Back;
        this.DarkScrollBars();
        Fill();
        // 모드 창처럼 Esc 로 닫는다 — 모양만 모드 창을 따르고 글쇠는 빠져 있었다(요청).
        KeyDown += (_, e) => { if (e.Key is System.Windows.Input.Key.Escape) { e.Handled = true; Close(); } };
    }

    /// <summary>수첩을 새로 짓는다 — 얼굴을 바꾸면 다시 부른다.</summary>
    private void Fill()
    {
        var player = _game.Player;
        var cities = _game.CityTable;
        var faces = _game.Faces;
        if (_game.Barmaids is not { } table) return;
        int mine = Barmaids.FortuneOf(player);

        var rows = new StackPanel { Margin = new Thickness(12, 10, 12, 4) };
        rows.Children.Add(new TextBlock
        {
            Text = $"내 궁합 코드 {mine}  (초상화 {player.Face} · {player.Age}세"
                 + $"{(player.Age >= BarmaidTable.AgedFrom ? " → +16" : "")})",
            FontWeight = FontWeights.Bold, FontSize = 15, Foreground = GameUi.Text,
            Margin = new Thickness(0, 0, 0, 8),
        });

        var met = table.Barmaids
                       .Where(b => player.LikingOf(b.Id) > 0)
                       .OrderByDescending(b => player.LikingOf(b.Id))
                       .ToList();

        if (met.Count == 0)
        {
            rows.Children.Add(new TextBlock
            {
                Text = "아직 낯을 튼 여급이 없습니다. 술집에서 한잔 사 보세요.",
                Foreground = GameUi.Text, Opacity = 0.7,
            });
        }

        foreach (var her in met) rows.Children.Add(Card(her, player, faces, cities, mine));

        var title = GameUi.TitleBar("여급 수첩", Close);
        GameUi.EnableDrag(this, title);
        var list = new Border
        {
            Margin = new Thickness(12, 8, 12, 4),
            BorderBrush = GameUi.Edge,
            BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)),
            Child = new ScrollViewer
            {
                Width = 700, Height = 500,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = rows,
            },
        };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 10),
        };
        buttons.Children.Add(new GameButton("닫기", Close, width: 110));

        var stack = new StackPanel();
        stack.Children.Add(title);
        stack.Children.Add(list);
        stack.Children.Add(buttons);
        Content = new Border
        {
            Background = GameUi.Back,
            BorderBrush = GameUi.Edge,
            BorderThickness = new Thickness(2),
            Margin = new Thickness(4),
            Child = stack,
        };
    }

    /// <summary>한 사람 — 얼굴과 신상, 그리고 친밀도 막대.</summary>
    private UIElement Card(BarmaidTable.Barmaid her, Player player, Portraits? faces,
                           CityTable cities, int mine)
    {
        int liking = player.LikingOf(her.Id);
        bool destined = BarmaidTable.Destined(mine, her.Fortune);
        bool wife = player.SpouseId == her.Id;

        var line = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 0, 8),
        };

        var px = faces?.TryGetBgra(her.Face, female: true);
        if (px != null)
        {
            var bmp = Portraits.Bitmap(px);
            bmp.Freeze();
            var image = new Image { Source = bmp, Width = Portraits.Width, Height = Portraits.Height };
            RenderOptions.SetBitmapScalingMode(image, Portraits.Scaling(image.Source));
            line.Children.Add(image);
        }

        var text = new StackPanel { Margin = new Thickness(10, 0, 0, 0), Width = 560 };
        text.Children.Add(new TextBlock
        {
            Text = $"{her.Name}   {cities.NameOf(her.City)}   {her.Year}~{her.LastYear}년"
                 + (wife ? "   ♥ 아내" : destined ? "   ★ 운명의 반려자" : ""),
            FontWeight = FontWeights.Bold,
            FontSize = 15,
            Foreground = GameUi.Text,
        });
        text.Children.Add(new TextBlock
        {
            Text = $"궁합 코드 {her.Fortune}  ·  {her.PersonalityName}  ·  {her.BloodName}"
                 + $"  ·  별자리 {her.Zodiac}",
            Foreground = GameUi.Text, Opacity = 0.9, FontSize = 13,
            Margin = new Thickness(0, 2, 0, 2),
        });
        text.Children.Add(new TextBlock { Text = $"친밀도 {liking} / {BarmaidTable.MaxLiking}", Foreground = GameUi.Text, FontSize = 13 });
        text.Children.Add(new Border
        {
            Height = 8,
            Width = 300,
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = new SolidColorBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF)),
            BorderBrush = GameUi.Edge, BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 2, 0, 0),
            Child = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                Width = 300.0 * liking / BarmaidTable.MaxLiking,
                Background = destined ? Brushes.Crimson : Brushes.SteelBlue,
            },
        });

        // 얼굴 바꾸기 — 그림을 골라 여자 초상화로 넣고 이 여급에 씌운다. 원래대로는 씌운 것만 걷는다(넣은 초상화는 남는다).
        int id = her.Id;
        var change = GameUi.PushButton("얼굴 바꾸기", () =>
        {
            int put = PortraitAddDialog.Show(this, female: true);
            if (put < 0) return;
            BarmaidEdits.SetFace(id, put);
            _game.ReloadFaces();   // 들고 있던 초상화 벌에는 새로 넣은 얼굴이 없다
            Fill();
        }, 100);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        buttons.Children.Add(change);
        if (BarmaidEdits.FaceOf(id) >= 0)
        {
            var back = GameUi.PushButton("원래 얼굴", () => { BarmaidEdits.SetFace(id, -1); Fill(); }, 100);
            back.Margin = new Thickness(6, 0, 0, 0);
            buttons.Children.Add(back);
        }
        text.Children.Add(buttons);

        line.Children.Add(text);
        return line;
    }

    /// <summary>수첩을 편다. 표를 못 읽었으면 그 까닭을 알린다.</summary>
    public static void Show(Window owner, Engine.Game game)
    {
        if (game.Barmaids is not { } table)
        {
            ConfirmDialog.Tell(owner, "여급 표를 읽지 못했습니다");
            return;
        }

        new BarmaidBookDialog(game)
        {
            Owner = owner,
        }.ShowDialog();
    }
}
