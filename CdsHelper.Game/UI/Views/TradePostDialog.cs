using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CdsHelper.Game.Engine.Market;
using CdsHelper.Support.Local.Models;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 교역소 「매매」 창 — 담아 두었다가 [결정] 한 번에 사고판다.
/// </summary>
/// <remarks>
/// cds95-mod 의 MarketUtilKR 매매 창(<c>plugins-src/MarketUtilKR/src/market.c</c>)을 옮겼다.
/// <code>
///   ┌ 매매 — 리스본 · 시세 100 · 통상 ───────────────────────────────┐
///   │ 이 도시가 파는 것                 │ 내 짐                [비우기] │
///   │ [그림] ★ 대포                     │ [그림] 대포                    │
///   │        단가 232닢 · 공급 100      │        50개  매각 155닢   +0   │
///   │        무게 20  리스본산 [1][10][100][모두] │ 리스본산 · 매입 232닢 [1][10][100][모두] │
///   │ …                                 │ …                              │
///   │ 소지금 1,000닢                    │ 지출  0닢                      │
///   │ 짐용량 ▓▓▓░░  120 → 170 / 300     │ 수입  0닢              [결정]  │
///   │ 짐중량 ▓▓░░░                      │ 수익  —                        │
///   └────────────────────────────────────────────────────────────────────┘
/// </code>
/// · 줄을 두 번 누르면 총량의 절반을 담는다(두 번이면 전량)<br/>
/// · [1][10][100] 은 그만큼 담고, [모두] 는 전량(다시 누르면 뺀다)<br/>
/// · [결정] 에서 먼저 팔고 그 돈으로 산다. 흥정 재주가 되면 「결정 / 값을 깎는다 / 돌아간다」 판이 뜬다
/// </remarks>
public sealed class TradePostDialog : GameWindow
{
    private const double ColumnWidth = 420, RowHeight = 60, Pic = 55;
    private const int VisibleRows = 8;

    private static readonly Brush Ink = Frozen(0x10, 0x10, 0x18);
    private static readonly Brush Dim = Frozen(0x5A, 0x50, 0x46);
    private static readonly Brush Cart = Frozen(25, 95, 55);
    private static readonly Brush Warn = Frozen(170, 30, 20);
    private static readonly Brush Gain = Frozen(30, 60, 150);
    private static readonly Brush RowAlt = Frozen(0xE6, 0xD8, 0xBA);
    private static readonly Brush BarBack = Frozen(0x20, 0x12, 0x12);
    private static readonly Brush BarUsed = Frozen(150, 55, 20);
    private static readonly Brush BarAdd = Frozen(60, 110, 190);
    private static readonly Brush BarFree = Frozen(0x7A, 0x6A, 0x5A);
    private static readonly Brush PanelBack = Frozen(49, 24, 24);
    private static readonly Brush PanelEdge = Frozen(226, 214, 189);

    private static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private readonly Engine.Game _game;
    private readonly Player _player;
    private readonly TradePost _post;
    private readonly int _city;
    private readonly string _cityName;
    private readonly Random _random = new();

    private List<TradePost.Row> _rows = [];
    private int[] _qty = [];
    private readonly int[] _sell = new int[Player.CargoSlots];

    /// <summary>흥정으로 깎인 값(%) · 이번에 몇 번 걸었나 · 판이 떠 있나.</summary>
    private int _pct = 100;

    /// <summary>
    /// 흥정한 횟수(<c>[+0xBC]</c>) — <b>교역소에 들어설 때만</b> 0 이 된다(<c>0x00480C30</c>). 매매 창을 닫았다
    /// 다시 열어도 이어진다.
    /// </summary>
    private static int _tries;

    /// <summary>거래가 섰거나 깨져 창을 닫는 길인지 — 그때는 「흥정만 걸고 나감」을 안 본다.</summary>
    private bool _settled;

    /// <summary>상인 얼굴(교역소 화자).</summary>
    private uint[]? _face;
    private bool _bargainOn;

    private string _message = "";
    private bool _messageWarn;

    private readonly Grid _root = new();

    /// <summary>오른쪽 칸에 그린 줄 — 짐 칸 번호(없으면 -1)와 왼쪽 줄 번호(없으면 -1).</summary>
    private readonly record struct Right(int Kind, int Origin, int Slot, int Row);

    private TradePostDialog(Engine.Game game, TradePost post, int city, string cityName)
    {
        _game = game;
        _player = game.Player;
        _post = post;
        _city = city;
        _cityName = cityName;

        // 매매 창을 열면 딸린 내륙 도시(바스라 ← 바그다드, 호르무즈 ← 사마르칸트 따위)를 알게 된다(제보 #104) — 그 특산품이
        // 이 항구에 들어온다. 도시정보를 볼 때(CityPicView.ShowCityInfo)와 같다. 원본은 항해 중 시야(0x0048D98F)로만 알아,
        // 바다에서 먼 내륙 도시 특산품은 도시정보를 한 번 열기 전까지 줄이 안 섰다.
        foreach (int inland in post.InlandOf(city))
            if (game.CityStanding(inland)) _player.Know(inland);

        Title = "매매";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = GameUi.Back;
        Content = _root;

        KeyDown += OnKey;
        Closing += (_, e) => { if (QuitBargain()) e.Cancel = true; };
        Reload();
    }

    // ── 셈 ───────────────────────────────────────────────────────────────────

    private void Reload()
    {
        _rows = _post.RowsOf(_player, _city);
        _qty = new int[_rows.Count];
        Array.Clear(_sell);
        _pct = 100;
        _wins = 0;
        _bargainOn = false;
        Paint();
    }

    private TradePost.Deal DealNow()
    {
        var plain = new TradePost.Deal(
            [.. _rows.Select((r, i) => (r, _qty[i])).Where(p => p.Item2 > 0)],
            [.. Enumerable.Range(0, _player.CargoHold.Count).Where(s => _sell[s] > 0).Select(s => (s, _sell[s]))]);
        return _wins > 0 ? plain with { Total = TradePost.Haggled(TradePost.CostOf(plain), _wins) } : plain;
    }

    /// <summary>흥정에 이긴 수 — 이길 때마다 총액이 95% 가 된다. 살 수량을 바꾸면 0 이 된다.</summary>
    private int _wins;

    /// <summary>악명을 올린다(<c>0x004697C0(1, n)</c> — 알림 없이, 끝에서 자른다).</summary>
    private void RaiseInfamy(int by) =>
        _player.Infamy = Math.Min(Engine.Sea.FleetRaid.MaxRenown, _player.Infamy + by);

    private int Cost => TradePost.CostOf(DealNow());
    private int Income => _post.GainOf(_player, _city, DealNow());

    /// <summary>팔아서 남는 것 — (여기 매각가 − 산 값) x 수량. 산 값을 모르는 짐은 원산지 시세로 센다.</summary>
    private int Profit => Enumerable.Range(0, _player.CargoHold.Count).Sum(s =>
    {
        var c = _player.CargoHold[s];
        return _sell[s] * (_post.SellPriceOf(_player, _city, c) - PaidOf(c));
    });

    /// <summary>
    /// 짐 한 개를 얼마에 샀는지 — 짐에 적힌 산 값(<see cref="Player.Cargo.Cost"/>), 모르면(옛 세이브 · 빼앗은 것)
    /// 원산지에서 지금 사는 값이다(버그 리포트 #14 — 예전에는 늘 원산지 시세를 「매입」으로 보였다).
    /// </summary>
    private int PaidOf(Player.Cargo c) => c.CostKnown ? c.Cost : _post.BuyPrice(_player, c.Origin, c.Kind);

    private int Pending(int kind, int origin) =>
        _rows.Select((r, i) => (r, i)).Where(p => p.r.Kind == kind && p.r.Origin == origin).Sum(p => _qty[p.i]);

    private List<Right> RightRows()
    {
        var list = new List<Right>();
        for (int s = 0; s < _player.CargoHold.Count; s++)
        {
            var c = _player.CargoHold[s];
            list.Add(new Right(c.Kind, c.Origin, s, _rows.FindIndex(r => r.Kind == c.Kind && r.Origin == c.Origin)));
        }
        for (int i = 0; i < _rows.Count; i++)
        {
            var r = _rows[i];
            if (_qty[i] <= 0 || list.Any(x => x.Kind == r.Kind && x.Origin == r.Origin)) continue;
            list.Add(new Right(r.Kind, r.Origin, -1, i));
        }
        return list;
    }

    private void AddBuy(int i, int n)
    {
        if (i < 0 || i >= _rows.Count) return;
        SetBuy(i, _qty[i] + n);
    }

    /// <summary>
    /// 살 수량을 박는다 — 늘릴 때는 짐용량 · 짐중량 · 돈(팔 것으로 들어올 돈까지)에 들어가는 만큼만 담고, 막혔으면 왜 막혔는지
    /// 아래에 알린다. 원본은 [결정]에서야 「짐이 넘친다」를 알려 담은 것을 도로 빼야 했다(건의).
    /// </summary>
    private void SetBuy(int i, int want)
    {
        var row = _rows[i];
        want = Math.Clamp(want, 0, row.Supply);
        if (want > _qty[i])
        {
            int others = _qty.Sum() - _qty[i] - _sell.Sum();
            int roomCount = _player.Capacity - _player.LoadedBarrels - others;
            int unit = _post.WeightOf(row.Kind);
            int otherWeight = _rows.Select((r, k) => k == i ? 0 : _qty[k] * _post.WeightOf(r.Kind)).Sum()
                              - Enumerable.Range(0, _player.CargoHold.Count).Sum(s => _sell[s] * _player.CargoHold[s].UnitWeight);
            int roomWeight = Player.IgnoresWeight() || unit <= 0 ? int.MaxValue : (_player.Tonnage - _player.LoadedWeight - otherWeight) / unit;
            int price = TradePost.Discounted(row.Price, _pct);
            long otherCost = (long)Cost - (long)_qty[i] * price;
            long budget = (long)_player.Gold + Income - otherCost;
            int roomGold = price <= 0 ? int.MaxValue : (int)Math.Clamp(budget / price, 0, int.MaxValue);

            roomCount = Math.Max(0, roomCount);
            roomWeight = Math.Max(0, roomWeight);
            int limit = Math.Min(roomCount, Math.Min(roomWeight, roomGold));
            int fit = Math.Max(_qty[i], Math.Min(want, limit));
            if (fit < want)
            {
                string why = limit == roomCount ? "짐칸이 모자라" : limit == roomWeight ? "적재중량이 모자라" : "돈이 모자라";
                Say(fit > _qty[i] ? $"{why} {fit:N0}개까지만 담았습니다" : $"{why} 더 담을 수 없습니다", warn: true);
            }
            want = fit;
        }
        _qty[i] = want;
        _wins = 0;
        Paint();
    }

    private void AddSell(int slot, int n)
    {
        if (slot < 0 || slot >= _player.CargoHold.Count) return;
        _sell[slot] = Math.Clamp(_sell[slot] + n, 0, _player.CargoHold[slot].Count);
        Paint();
    }

    private void Say(string text, bool warn)
    {
        _message = text;
        _messageWarn = warn;
    }

    // ── 결정 · 흥정 ──────────────────────────────────────────────────────────

    /// <remarks>
    /// 원본은 [결정]을 누르는 자리(<c>0x00415CB0</c>)에서 먼저 품목 수 · 무게 · 자리 · 돈을 본다(<c>0x00415A70</c>).
    /// 걸리면 <c>0x996</c> 을 안 내므로 <b>흥정 판까지 가지 않는다</b> — 안 될 거래로 깎다가 악명이 오르고
    /// 상인이 물건을 거둬 가는 일이 없다.
    /// <para>
    /// 깎인 값은 <b>살 수량을 바꾸기 전까지</b> 남는다. 원본은 깎일 때마다 구입 창 소계(<c>+0xC0</c>)를 그 값으로
    /// 바꿔 두고(<c>0x00415980</c>), [결정]은 그 소계를 읽는다(<c>0x00415960</c>). 소계를 다시 셈하는 것은 수량 창을
    /// 닫을 때(<c>0x004154E6</c> 의 <c>0x004150B0(-1)</c>)뿐이라 「돌아간다」로 나왔다가 다시 [결정]해도 깎인 값이다.
    /// </para>
    /// </remarks>
    private void Decide()
    {
        if (_bargainOn) return;
        var why = _post.Check(_player, _city, DealNow());
        if (why != TradePost.Outcome.Ok) { Block(why); return; }
        int cost = Cost;
        if (!_post.CanBargain(_player, _city, cost, CrewTongue)) { Apply(close: true); return; }
        _bargainOn = true;
        Paint();
    }

    /// <summary>
    /// 거래를 막는 말 — <b>부관이 있으면 「제독, 」이 붙는 두 벌</b>이고 부관이 말한다(<c>0x00469680</c>).
    /// 품목 수 말의 부관 없는 쪽만 마침표가 없다 — 원본 글 그대로다(<c>0x00532F60</c>).
    /// </summary>
    private void Block(TradePost.Outcome outcome)
    {
        bool mate = _player.MateAt(0).Length > 0;
        string? word = outcome switch
        {
            TradePost.Outcome.NotEnoughGold => mate ? "제독, 금화가 모자랍니다." : "금화가 모자랍니다.",
            TradePost.Outcome.HoldFull => mate ? "제독, 실을 장소가 없습니다." : "실을 장소가 없습니다.",
            // 원본 글(「너무 무거워 배가 가라앉고 맙니다.」)은 무엇이 넘쳤는지 흐려 바꿨다.
            TradePost.Outcome.TooHeavy => mate ? "제독, 중량을 초과하고 있습니다."
                                              : "중량을 초과하고 있습니다.",
            TradePost.Outcome.NoSlot => mate ? $"제독, 실을 수 있는 것은 {Player.CargoSlots} 품목까지입니다."
                                             : $"실을 수 있는 것은 {Player.CargoSlots} 품목까지입니다",
            _ => null,
        };
        if (word == null)
        {
            Say(outcome == TradePost.Outcome.Nothing ? "담은 것이 없습니다." : "공급량이 모자랍니다.", true);
            Paint();
            return;
        }
        if (_game.MateSpeaks is { } aide) TalkDialog.Say(this, aide, "", word);
        else NoticeDialog.Show(this, word);
    }

    private void Apply(bool close)
    {
        var deal = DealNow();
        int cost = TradePost.CostOf(deal), gain = _post.GainOf(_player, _city, deal);
        var outcome = _post.Apply(_player, _city, deal);
        if (outcome != TradePost.Outcome.Ok)
        {
            // 흥정 전에 이미 보았으니(Decide) 여기 닿는 일은 거의 없다 — 깎인 값으로 셈이 달라졌을 때뿐이다.
            Block(outcome);
            _pct = 100;
            _wins = 0;
            _bargainOn = false;
            Paint();
            return;
        }

        int keep = _tries;
        string said = _message;
        Reload();
        if (close) { _settled = true; Close(); return; }
        Say(keep > 0 ? $"{said}  (지출 {cost:N0}닢 · 수입 {gain:N0}닢)" : $"지출 {cost:N0}닢 · 수입 {gain:N0}닢.", false);
        Paint();
    }

    /// <summary>
    /// 부관(부하 첫 자리)의 회계 — 흥정 굴림이 제독 것과 견준다(<c>0x00481330</c>).
    /// 부관이 없거나 인물표를 못 읽으면 −1 이다.
    /// </summary>
    private int MateAccounting()
    {
        string mate = _player.MateAt(0);
        if (mate.Length == 0) return -1;
        if (_game.World?.People.FirstOrDefault(r => r.Name == mate) is not { } row) return -1;
        return Skill.Accounting < row.Skills.Length ? row.Skills[Skill.Accounting] : -1;
    }

    /// <summary>
    /// 부관(자리 0)·통역(자리 3) 가운데 그 언어를 가장 잘하는 수준 — 흥정 게이트가 주인공 것과 견준다(<c>0x00468FE0</c>).
    /// </summary>
    private int CrewTongue(int language)
    {
        int best = 0;
        foreach (int slot in Engine.Town.KeeperTongue.RelaySlots)
        {
            string mate = _player.MateAt(slot);
            if (mate.Length == 0 || _game.World?.People.FirstOrDefault(r => r.Name == mate) is not { } row) continue;
            if (language < row.Languages.Length) best = Math.Max(best, row.Languages[language]);
        }
        return best;
    }

    /// <summary>판에서 고른 것 — 0 결정, 1 값을 깎는다, 2 돌아간다.</summary>
    private void Pick(int k)
    {
        if (k == 0) { _bargainOn = false; Apply(close: true); return; }
        if (k != 1) { _bargainOn = false; Paint(); return; }

        RaiseInfamy(TradePost.HaggleInfamy);
        bool ok = TradePost.RollBargain(_player, _random, MateAccounting());
        if (ok) _wins++;
        // 상인은 깎을 때마다 제 얼굴로 한 마디 한다(0x004812B8 → 0x00481380 → 0x004692E0) — 성립·결렬 때만이 아니다.
        TalkDialog.Say(this, _face, "", TradePost.BargainLine(ok, _tries, Cost));
        _tries++;

        // 세 번째에 이기면 그 값으로 거래가 서고 창이 닫힌다(0x004812DA → 0x00481430 → 0x0048187F).
        if (ok && _tries >= TradePost.BargainWins)
        {
            RaiseInfamy(TradePost.HaggleWinInfamy);
            _bargainOn = false;
            Apply(close: true);
            return;
        }
        // 두 번 넘게 지면 흥정이 깨진다 — 상인이 물건을 거둬 가고(0x00481190) 창이 닫힌다.
        if (!ok && _tries >= TradePost.BargainLosses)
        {
            int cut = _tries >= 3 ? TradePost.CutHard : TradePost.CutBreak;
            _post.CutSupply(_player, _city, cut);
            _settled = true;
            Close();
            return;
        }
        Paint();
    }

    /// <summary>
    /// 흥정만 걸고 나갈 때(<c>0x00481832</c>) — 흥정한 적이 있으면 상인 얼굴로 한 마디 하고 닫힌다.
    /// </summary>
    /// <remarks>
    /// 남은 공급이 하나도 없으면(<c>0x00480F70</c>) 「미안하지만, 자네에게 팔 물건은 아무것도 없네.」로
    /// 끝이고, 있으면 「날 바보 취급하는 건가?…」와 함께 10% 를 거둬 간다. 창은 어느 쪽이든 닫힌다.
    /// </remarks>
    private bool QuitBargain()
    {
        if (_settled || _tries <= 0) return false;
        _settled = true;
        if (!_post.HasSupply(_player, _city))
        {
            TalkDialog.Say(this, _face, "", "미안하지만, 자네에게 팔 물건은 아무것도 없네.");
            return false;
        }
        TalkDialog.Say(this, _face, "", TradePost.QuitLine);
        _post.CutSupply(_player, _city, TradePost.CutQuit);
        return false;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (_bargainOn)
        {
            e.Handled = true;
            if (e.Key is >= Key.D1 and <= Key.D3) Pick(e.Key - Key.D1);
            else if (e.Key == Key.Enter) Pick(0);
            else if (e.Key == Key.Escape) Pick(2);
            return;
        }
        switch (e.Key)
        {
            case Key.Enter: Decide(); e.Handled = true; break;
            case Key.Escape: Close(); e.Handled = true; break;
            case Key.F5: Say("", false); Reload(); e.Handled = true; break;
        }
    }

    // ── 그리기 ───────────────────────────────────────────────────────────────

    private void Paint()
    {
        _root.Children.Clear();

        var body = new StackPanel { IsHitTestVisible = !_bargainOn };
        // 제목은 게임 글꼴 조각으로 찍는다 — CP949 에 없는 「—」는 ? 로, 기호 영역의 「·」는 빈칸으로
        // 나오므로 한글·ASCII 만 쓴다.
        var title = GameUi.TitleBar($"{_cityName} 매매 (시세 {_game.Rates.Of(_city)}, {CityState.NameOf(_game.Rates.StateOf(_city))})", Close);
        GameUi.EnableDrag(this, title);
        body.Children.Add(title);

        var columns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 6, 8, 0) };
        columns.Children.Add(LeftColumn());
        columns.Children.Add(RightColumn());
        body.Children.Add(columns);
        body.Children.Add(Bottom());

        _root.Children.Add(GameUi.DialogEdge(body));
        if (_bargainOn) _root.Children.Add(BargainPanel());
    }

    private FrameworkElement LeftColumn()
    {
        var panel = new StackPanel { Width = ColumnWidth, Margin = new Thickness(0, 0, 12, 0) };
        panel.Children.Add(Header("이 도시가 파는 것", null));

        var list = new StackPanel();
        for (int i = 0; i < _rows.Count; i++) list.Children.Add(BuyRow(i));
        panel.Children.Add(ListBox(list, _rows.Count == 0 ? "이 도시에는 파는 것이 없습니다." : null));
        return panel;
    }

    private FrameworkElement RightColumn()
    {
        var panel = new StackPanel { Width = ColumnWidth };
        panel.Children.Add(Header("내 짐", new GameButton("비우기", () =>
        {
            Array.Clear(_qty);
            _wins = 0;
            Array.Clear(_sell);
            Say("", false);
            Paint();
        }) { Margin = default }));

        var rights = RightRows();
        var list = new StackPanel();
        for (int v = 0; v < rights.Count; v++) list.Children.Add(CargoRow(v, rights[v]));
        panel.Children.Add(ListBox(list, rights.Count == 0 ? "실은 것이 없습니다." : null));
        return panel;
    }

    private static FrameworkElement Header(string text, UIElement? right)
    {
        var line = new DockPanel { Height = 28, LastChildFill = true };
        if (right != null)
        {
            DockPanel.SetDock(right, Dock.Right);
            line.Children.Add(right);
        }
        line.Children.Add(Light(text, 15));
        return line;
    }

    private static FrameworkElement ListBox(StackPanel list, string? empty)
    {
        var inside = new Grid { Height = RowHeight * VisibleRows + 6 };
        inside.Children.Add(GameUi.Scroller(list, RowHeight * VisibleRows + 6));
        if (empty != null)
            inside.Children.Add(new TextBlock
            {
                Text = empty,
                Foreground = Ink,
                FontSize = 14,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            });
        return new Border
        {
            Background = GameUi.PageFill,
            BorderBrush = GameUi.Edge,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(3),
            Child = inside,
        };
    }

    private FrameworkElement BuyRow(int i)
    {
        var row = _rows[i];
        int q = _qty[i], rest = Math.Max(0, row.Supply - q);
        string name = row.Kind == _post.SpecialOf(_player, _city) && row.Origin == _city
            ? $"★ {_post.NameOf(row.Kind)}" : _post.NameOf(row.Kind);

        var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        lines.Children.Add(NameLine(name, row.Kind));
        lines.Children.Add(Dark($"단가 {row.Price:N0}닢 · 공급 {rest:N0}", 14, q > 0 && rest == 0 ? Cart : Ink));
        var third = new StackPanel { Orientation = Orientation.Horizontal };
        third.Children.Add(Dark($"무게 {_post.WeightOf(row.Kind)}   ", 12, Ink));
        third.Children.Add(Dark($"{CityName(row.Origin)}산", 12, q > 0 ? Cart : Dim));
        lines.Children.Add(third);

        var buttons = StepButtons(n => AddBuy(i, n),
            () => SetBuy(i, _qty[i] >= row.Supply ? 0 : row.Supply),
            () => SetBuy(i, NextShare(_qty[i], row.Supply)));

        var border = Row(i, row.Kind, lines, buttons);
        border.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) AddBuy(i, (row.Supply + 1) / 2);
        };
        return border;
    }

    private FrameworkElement CargoRow(int v, Right r)
    {
        int have = r.Slot >= 0 ? _player.CargoHold[r.Slot].Count : 0;
        int pend = Pending(r.Kind, r.Origin);
        int sell = r.Slot >= 0 ? _sell[r.Slot] : 0;
        // 썩은 짐(기한 0)은 0 닢이다(0x004810BC).
        int here = r.Slot >= 0 ? _post.SellPriceOf(_player, _city, _player.CargoHold[r.Slot])
                               : _post.SellPrice(_player, _city, r.Kind);
        // 실은 짐은 산 값, 아직 안 산 줄은 원산지에서 지금 사는 값이다.
        bool guessed = r.Slot >= 0 && !_player.CargoHold[r.Slot].CostKnown;
        int buy = r.Slot >= 0 ? PaidOf(_player.CargoHold[r.Slot]) : _post.BuyPrice(_player, r.Origin, r.Kind);
        int diff = here - buy;

        var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        lines.Children.Add(NameLine(_post.NameOf(r.Kind), r.Kind));

        var second = new DockPanel { LastChildFill = true };
        var count = Dark(have + pend > 0 ? $"{have + pend:N0}개" : "아직 없음", 14, pend > 0 ? Cart : Ink);
        count.Width = 62;
        DockPanel.SetDock(count, Dock.Left);
        second.Children.Add(count);
        if (r.Slot >= 0 && buy > 0)
        {
            var mark = Dark(diff >= 0 ? $"+{diff:N0}" : $"−{-diff:N0}", 12, diff >= 0 ? Gain : Warn);
            DockPanel.SetDock(mark, Dock.Right);
            second.Children.Add(mark);
            second.Children.Add(Dark($"매각 {here:N0}닢", 14, diff >= 0 ? Gain : Warn));
        }
        lines.Children.Add(second);

        string third = sell > 0 ? $"{CityName(r.Origin)}산 · 팔 것 {sell:N0}개 ({sell * here:N0}닢)"
                     : buy > 0 ? guessed ? $"{CityName(r.Origin)}산 · 원산지 시세 {buy:N0}닢"
                                         : $"{CityName(r.Origin)}산 · 매입 {buy:N0}닢"
                     : $"{CityName(r.Origin)}산";
        // 썩는 짐이면 내구도(남은 달)를 붙인다 — 원본 수량 창의 「내구도」(0x00532F08) 값이다.
        if (r.Slot >= 0 && _player.CargoHold[r.Slot] is { Shelf: not Player.NeverSpoils } kept)
            third += kept.Spoiled ? " · 썩었다" : $" · 내구도 {kept.Months}";
        lines.Children.Add(Dark(third, 12, sell > 0 ? Warn : pend > 0 ? Cart : Dim));

        FrameworkElement buttons;
        if (r.Slot >= 0)
        {
            int slot = r.Slot;
            buttons = StepButtons(n => AddSell(slot, n),
                () => { _sell[slot] = _sell[slot] >= have ? 0 : have; Paint(); },
                () => { _sell[slot] = NextShare(_sell[slot], have); Paint(); });
        }
        else
        {
            int at = r.Row;
            buttons = Small("비움", () => { if (at >= 0) _qty[at] = 0; _wins = 0; Paint(); }, 50);
        }

        var border = Row(v, r.Kind, lines, buttons);
        if (r.Slot >= 0)
            border.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount == 2) AddSell(r.Slot, (have + 1) / 2);
            };
        return border;
    }

    /// <summary>
    /// 첫 줄 — 교역품 이름, 모드 「교역품별 시세」면 오른쪽 끝에 이 도시의 그 물건 시세(%)와 판 개수를 붙인다. 많이 팔면 내려간다.
    /// </summary>
    /// <remarks>
    /// 시세는 예전에 셋째 줄 끝에 붙였는데, 그 줄은 원산지 · 매입가 · 팔 것 · 내구도까지 들어 길어서 잘려 안 보였다
    /// (버그 리포트 #14). 이름 줄은 짧아 늘 보인다.
    /// </remarks>
    private FrameworkElement NameLine(string name, int kind)
    {
        if (!Local.Settings.GameSettings.GoodsMarkets) return Dark(name, 14, Ink);
        var line = new DockPanel { LastChildFill = true };
        // 이 도시에 판 개수가 쌓여 있으면 붙인다 — 많이 풀릴수록 값이 내려간다(요청).
        int sold = _player.GoodsSoldOf(_city, kind);
        string glut = sold > 0 ? $" · 판매 {sold}개" : "";
        var rate = Dark($"   시세 {_player.GoodsRateOf(_city, kind)}%{glut}", 12, Dim);
        rate.VerticalAlignment = VerticalAlignment.Bottom;
        DockPanel.SetDock(rate, Dock.Right);
        line.Children.Add(rate);
        line.Children.Add(Dark(name, 14, Ink));
        return line;
    }

    private Border Row(int index, int kind, FrameworkElement lines, FrameworkElement buttons)
    {
        var pic = new Border
        {
            Width = Pic,
            Height = Pic,
            Background = GameUi.InfoBack,
            BorderBrush = GameUi.Edge,
            BorderThickness = new Thickness(1),
            Margin = new Thickness(4, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (_post.Goods.Find(kind) is { } goods && _game.ItemPictures?.TryGetImage(goods.Pic) is { } image)
            pic.Child = new Image { Source = image, Stretch = Stretch.Uniform };

        buttons.VerticalAlignment = VerticalAlignment.Bottom;
        buttons.Margin = new Thickness(4, 0, 4, 6);

        var dock = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(pic, Dock.Left);
        dock.Children.Add(pic);
        DockPanel.SetDock(buttons, Dock.Right);
        dock.Children.Add(buttons);
        dock.Children.Add(lines);

        var border = new Border
        {
            Height = RowHeight,
            Background = index % 2 == 1 ? RowAlt : Brushes.Transparent,
            Child = dock,
        };
        border.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            AskGoodsInfo(kind);
        };
        // 왼쪽 단추로 누르면 곧바로 「비싸게 팔리는 도시」 — 매입 정보 순위처럼(요청). 수량 단추는 제 누름을 삼켜 여기 안 온다.
        border.Cursor = Cursors.Hand;
        border.MouseLeftButtonUp += (_, e) =>
        {
            if (e.Handled || _game.Goods?.Find(kind) is null) return;
            e.Handled = true;
            CityPriceDialog.Show(this, _game, _city, buyersOf: kind);
        };
        return border;
    }

    /// <summary>
    /// 줄을 오른쪽 단추로 누르면 교역품 이름을 제목으로 「정보를 본다 / 그만둔다」를 묻고, 「정보를 본다」면
    /// 교역품 정보창을 띄운다(<c>0x00415510</c>). 사는 목록·파는 목록이 한 클래스라(vtable <c>0x004C9FC8</c> 의
    /// <c>+0xF4</c>, 목록 바탕이 오른쪽 단추일 때 <c>0x004B52D8</c> 에서 부른다) 두 쪽 다 이렇다.
    /// </summary>
    /// <remarks>
    /// <code>
    ///   41558f  제목 = 0x0042E310(교역품) — 교역품 이름
    ///   41559c  0x00469C40(["정보를 본다" 0x00532F10, "그만둔다" 0x00532F20]) — 첫 줄(0)이라야 연다
    ///   41560f  0x0046D520 — 교역품 정보창(320x160, [취소])
    /// </code>
    /// </remarks>
    private void AskGoodsInfo(int kind)
    {
        if (_game.Goods?.Find(kind) is null) return;
        // 「비싸게 팔리는 도시」 — 매입 정보 순위처럼 어느 도시에서 비싸게 팔리는지(요청). 시세 창의 그 쪽으로 연다.
        switch (ChoiceDialog.Pick(this, _post.NameOf(kind), ["정보를 본다", "비싸게 팔리는 도시", "그만둔다"]))
        {
            case 0: GoodsInfoDialog.Show(this, _game, kind); break;
            case 1: CityPriceDialog.Show(this, _game, _city, buyersOf: kind); break;
        }
    }

    /// <param name="share">
    /// 단추 줄을 오른쪽 단추로 누를 때 — 원본 수량 창처럼 전부 · 절반 · 0 을 돈다(<see cref="CountDialog.NextShare"/>).
    /// 줄의 다른 자리는 그대로 교역품 정보다(<see cref="AskGoodsInfo"/>).
    /// </param>
    private StackPanel StepButtons(Action<int> add, Action all, Action share)
    {
        // 바탕을 깔아야 단추 사이 틈을 눌러도 여기서 받는다 — 안 그러면 줄(교역품 정보)로 샌다.
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent };
        foreach (int n in (int[])[1, 10, 100])
            panel.Children.Add(Small($"{n}", () => add(n), n switch { 1 => 26, 10 => 32, _ => 40 }));
        panel.Children.Add(Small("모두", all, 50));
        panel.MouseRightButtonUp += (_, e) => { e.Handled = true; share(); };
        // 단추 사이 틈을 왼쪽으로 눌러도 줄의 「비싸게 팔리는 도시」가 뜨지 않게 여기서 삼킨다.
        panel.MouseLeftButtonUp += (_, e) => e.Handled = true;
        return panel;
    }

    private static int NextShare(int now, int max) => CountDialog.NextShare(now, max);

    private static Border Small(string text, Action run, double width)
    {
        var b = GameUi.PushButton(text, run, width);
        b.Margin = new Thickness(2, 0, 0, 0);
        b.Padding = new Thickness(0);
        // 누르기 좋게 높이를 키운다(요청) — 글은 가운데에.
        b.Height = 28;
        if (b.Child is TextBlock t) { t.FontSize = 13; t.VerticalAlignment = VerticalAlignment.Center; }
        return b;
    }

    private FrameworkElement Bottom()
    {
        int cost = Cost, income = Income, profit = Profit;
        int addCount = _qty.Sum() - _sell.Sum();
        int addWeight = _rows.Select((r, i) => _qty[i] * _post.WeightOf(r.Kind)).Sum()
                        - Enumerable.Range(0, _player.CargoHold.Count).Sum(s => _sell[s] * _player.CargoHold[s].UnitWeight);

        var left = new StackPanel { Width = ColumnWidth, Margin = new Thickness(0, 0, 12, 0) };
        left.Children.Add(Light($"소지금 {_player.Gold:N0}닢", 15));
        left.Children.Add(BarLine("짐용량", _player.LoadedBarrels, addCount, _player.Capacity));
        // 모드 「중량 없음」이면 무게로 안 막으니 막대도 안 세운다.
        if (!Player.IgnoresWeight())
            left.Children.Add(BarLine("짐중량", _player.LoadedWeight, addWeight, _player.Tonnage));
        if (_message.Length > 0)
            left.Children.Add(new TextBlock
            {
                Text = _message,
                Foreground = _messageWarn ? Frozen(240, 120, 100) : GameUi.Text,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0),
            });

        var sums = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        sums.Children.Add(Pair(_pct < 100 ? $"지출({100 - _pct}%↓)" : "지출", $"{cost:N0}닢", GameUi.Text));
        sums.Children.Add(Pair("수입", $"{income:N0}닢", GameUi.Text));
        sums.Children.Add(income > 0
            ? Pair("수익", profit >= 0 ? $"+{profit:N0}닢" : $"−{-profit:N0}닢",
                   profit >= 0 ? Frozen(140, 180, 240) : Frozen(240, 120, 100))
            : Pair("수익", "—", GameUi.Text));

        // 돈이 아니라 담은 것으로 켠다 — 썩은 짐(0 닢)만 팔 때도 눌려야 한다. 원본도 0 닢에 판다(0x004810C1 · 0x00481430).
        // 예전에는 지출·수입이 둘 다 0 이면 꺼져서, 썩은 짐을 같은 물건을 새로 사며 함께 팔 수밖에 없었다(버그 리포트 #40).
        var decide = new GameButton("결정", Decide, width: 90) { On = _qty.Sum() > 0 || _sell.Sum() > 0 };
        var right = new DockPanel { Width = ColumnWidth, LastChildFill = true };
        DockPanel.SetDock(decide, Dock.Right);
        right.Children.Add(decide);
        right.Children.Add(sums);

        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 8, 8, 10) };
        line.Children.Add(left);
        line.Children.Add(right);
        return line;
    }

    private static FrameworkElement Pair(string name, string value, Brush color)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 1) };
        var label = Light(name, 14);
        label.Width = 90;
        label.TextAlignment = TextAlignment.Right;
        line.Children.Add(label);
        var val = Light(value, 14);
        val.Margin = new Thickness(10, 0, 0, 0);
        val.Foreground = color;
        line.Children.Add(val);
        return line;
    }

    /// <summary>짐칸 막대 — 실은 것(짙은 빨강) · 담은 것(파랑) · 파느라 빌 자리(회색).</summary>
    /// <summary>
    /// 「짐용량 ▓▓░░ 120 → 170 / 300」 막대 한 줄. T 매입 정보 창(<see cref="CargoRankDialog"/>)도 같은 막대를 쓴다.
    /// </summary>
    internal static FrameworkElement BarLine(string name, int used, int add, int max)
    {
        int after = used + add;
        double width = 220;
        double Px(int v) => max <= 0 ? 0 : Math.Clamp(width * v / max, 0, width);

        var bar = new Canvas { Width = width, Height = 12, Background = BarBack, ClipToBounds = true };
        void Fill(double from, double to, Brush brush)
        {
            if (to <= from) return;
            var r = new Border { Width = to - from, Height = 12, Background = brush };
            Canvas.SetLeft(r, from);
            bar.Children.Add(r);
        }
        Fill(0, Px(Math.Min(used, after)), BarUsed);
        if (after > used) Fill(Px(used), Px(after), after > max ? Warn : BarAdd);
        else Fill(Px(after), Px(used), BarFree);

        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
        var label = Light(name, 13);
        label.Width = 52;
        line.Children.Add(label);
        line.Children.Add(new Border
        {
            BorderBrush = GameUi.Edge,
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = bar,
        });
        var text = Light(add != 0 ? $"{used:N0} → {after:N0} / {max:N0}" : $"{used:N0} / {max:N0}", 13);
        text.Margin = new Thickness(8, 0, 0, 0);
        if (after > max) text.Foreground = Frozen(240, 120, 100);
        line.Children.Add(text);
        return line;
    }

    /// <summary>상인의 판 — 짙은 자주갈색 바탕에 크림 테두리 두 줄, 게임 띠 단추 셋.</summary>
    private FrameworkElement BargainPanel()
    {
        var stack = new StackPanel { Margin = new Thickness(12) };
        string[] names = ["결정", "값을 깎는다", "돌아간다"];
        for (int k = 0; k < names.Length; k++)
        {
            int pick = k;
            stack.Children.Add(new GameButton(names[k], () => Pick(pick), width: 136)
            {
                Margin = new Thickness(0, k == 0 ? 0 : 2, 0, 0),
            });
        }
        return new Border
        {
            Background = PanelBack,
            BorderBrush = PanelEdge,
            BorderThickness = new Thickness(2),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = stack,
        };
    }

    private static TextBlock Dark(string text, double size, Brush color) => new()
    {
        Text = text,
        Foreground = color,
        FontSize = size,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private static TextBlock Light(string text, double size) => new()
    {
        Text = text,
        Foreground = GameUi.Text,
        FontSize = size,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private string CityName(int city) =>
        city == _city ? _cityName : _game.CityTable.NameOf(city) is { Length: > 0 } name ? name : $"도시 {city}";

    // ── 열기 ────────────────────────────────────────────────────────────────

    /// <summary>
    /// 들어설 때의 한마디(<c>0x00480B50</c>) — <b>부관이 있으면 부관이 이른다</b>.
    /// </summary>
    /// <remarks>
    /// <code>
    ///   0x00532610  부관 「제독, 여기는 교역소입니다. 무언가 거래를 하실 건가요?」
    ///   0x00532648  아니면 「이봐요, 좋은 물건있으니 사 가지고 안 가겠나?」
    /// </code>
    /// </remarks>
    public static void Greet(Window owner, Engine.Game game, int culture)
    {
        _tries = 0;   // 들어설 때 흥정 횟수를 비운다(0x00480C30)
        if (game.AideFace is { } aide)
            TalkDialog.Say(owner, aide, "", "제독, 여기는 교역소입니다. 무언가 거래를 하실 건가요?");
        else
            ConfirmDialog.Tell(owner, "이봐요, 좋은 물건있으니 사 가지고 안 가겠나?",
                               face: game.SpeakerFace(TradingPostCode, culture));
    }

    /// <summary>교역소의 건물 코드(화자표).</summary>
    public const int TradingPostCode = 1;

    /// <summary>
    /// 매매 창을 연다. 배가 없으면 「제독, 배가 없습니다」(<c>0x00532958</c>),
    /// 사고팔 것이 둘 다 없으면 「미안하지만, 자네에게 팔 물건은 아무것도 없네.」(<c>0x00532928</c>).
    /// </summary>
    public static void Show(Window owner, Engine.Game game, TradePost post, int city, string cityName,
                            int culture)
    {
        var face = game.SpeakerFace(TradingPostCode, culture);
        if (game.Player.Ships.Count == 0)
        {
            ConfirmDialog.Tell(owner, "제독, 배가 없습니다", face: face);
            return;
        }
        if (!post.HasGoods(game.Player, city) && game.Player.CargoHold.Count == 0)
        {
            // 말은 전역 대본 「마을대사」가 한다(대사 사건) - 대본이 그 줄을 안 맡았으면 엔진 대사가 나온다.
            Engine.Disev.TownLines.Say(owner, game, "교역소.팔것없음",
                () => ConfirmDialog.Tell(owner, "미안하지만, 자네에게 팔 물건은 아무것도 없네.", face: face));
            // 원본에 없는 한 마디 - 이 고장 물건이 판매 깃발에 걸려 있으면 까닭을 일러 준다. 안 그러면 왜 비었는지 알 길이 없다.
            if (post.LockedOf(game.Player, city) is { Count: > 0 } locked)
            {
                string names = string.Join(", ", locked.Select(post.NameOf));
                string particle = GameUi.Josa(post.NameOf(locked[^1]), "은", "는");
                Engine.Disev.TownLines.Say(owner, game, "교역소.미발견",
                    () => ConfirmDialog.Tell(owner, $"이 고장의 {names}{particle} 아직 세상에 알려지지 않아서 말이지.", face: face),
                    ("교역품", names), ("은는", particle));
            }
            return;
        }
        new TradePostDialog(game, post, city, cityName) { Owner = owner, _face = face }.ShowDialog();
    }
}
