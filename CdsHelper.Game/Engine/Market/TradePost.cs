using CdsHelper.Game.Local.Helpers;
using CdsHelper.Support.Local.Models;

namespace CdsHelper.Game.Engine.Market;

/// <summary>
/// 교역소 매매 규칙 — 무엇을 파는지, 얼마인지, 사고팔면 무엇이 바뀌는지.
/// </summary>
/// <remarks>
/// 게임 교역 대화(<c>0x00481580</c>)가 두 목록을 만든다.
/// <code>
///   0x480CC0  판매 목록(도시가 파는 것) — 지역 공통품 · 제 특산품 · 연결 내륙도시 특산품
///   0x481070  매각 목록(내 짐)          — 짐 여덟 칸 그대로, 품목 제한 없음
///   0x480890  매각가(종류) — 구입 단가는 그 3/2
///   0x481430  거래 성립 — 팔고 사고, 재고를 빼고, 오간 돈만큼 시세가 움직인다
///   0x4811E0  흥정 — 한 번에 95%, 성공 셋째면 그대로 성립, 실패 둘째면 결렬
/// </code>
/// 창(<see cref="UI.Views.TradePostDialog"/>)은 cds95-mod 의 MarketUtilKR 매매 창을 옮긴 것이고,
/// 규칙은 모두 여기서만 정한다.
///
/// 값은 향신료·신대륙 기호품의 햇수 보정(<see cref="GoodsTrend"/>)을 거쳐 시세를 곱하고, 맨 끝에
/// 도시 상태 보정(<see cref="CityState.Adjust"/>)을 건다.
///
/// <b>판매 게이트</b>(<c>0x0058BAB0</c>)는 처음 값(<see cref="TradeTable.OnSale"/>)에 발견 대본이 켠 것
/// (<see cref="Player.ActiveGoods"/>)을 더해 본다 — 상아는 코끼리의 무덤을 찾기 전까지 교역소에 안 나온다.
/// </remarks>
public sealed class TradePost
{
    /// <summary>판매 목록 한 줄.</summary>
    /// <param name="Kind">교역품 종류(0~69).</param>
    /// <param name="Origin">원산지 도시. 공통품과 제 특산품은 이 도시, 수입품은 내륙도시다 — 재고도 여기서 뺀다.</param>
    /// <param name="Cell">재고 칸. 공통품 0~4, 특산품 <see cref="SpecialCell"/>.</param>
    /// <param name="Price">구입 단가.</param>
    /// <param name="Supply">공급량(남은 재고).</param>
    public readonly record struct Row(int Kind, int Origin, int Cell, int Price, int Supply);

    /// <summary>재고 칸 가운데 특산품 칸과, 재고를 적은 달 칸.</summary>
    public const int SpecialCell = 5, MonthCell = 6;

    /// <summary>재고 한도 표(<c>0x0053CE40</c>) — 공통품은 규모로, 특산품은 도시 표 <c>+0x38</c> 로 고른다.</summary>
    private static readonly int[] StockCaps = [20, 50, 100, 200, 350, 500, 700, 1000];

    /// <summary>귀금속(금·은) 분류 — 시세를 안 곱한다.</summary>
    private const int PreciousCategory = 2;

    /// <summary>시세가 움직일 수 있는 폭(<c>0x00481430</c>).</summary>
    private const int MinRate = 1, MaxRate = 250, MaxRateStep = 50;

    /// <summary>흥정 — 한 번 깎일 때마다 이만큼(%)이 된다(<c>0x00481287</c>).</summary>
    public const int BargainPct = 95;

    /// <summary>성공이 이만큼 쌓이면 더 못 깎고 그대로 산다(<c>0x004812D1</c>).</summary>
    public const int BargainWins = 3;

    /// <summary>실패가 이만큼이면 거래가 깨진다(<c>0x004812F6</c>).</summary>
    public const int BargainLosses = 2;

    /// <summary>흥정 메뉴가 뜨려면 그 나라 말이 이 자리 이상이어야 한다(<c>0x00481400</c>).</summary>
    private const int BargainTongue = 2;

    /// <summary>공급량 벌칙(%) — 결렬 · 세 번 넘게 걸고 결렬 · 흥정만 걸고 나감(<c>0x00481190</c>).</summary>
    public const int CutBreak = 50, CutHard = 100, CutQuit = 10;

    /// <summary>성공 확률표(<c>0x00569330</c>) — 기능 칸 9(회계) 0~3.</summary>
    private static readonly int[] BargainOdds = [40, 70, 85, 95];

    private readonly TradeTable _table;
    private readonly GoodsTable _goods;
    private readonly MarketRates _rates;
    private readonly CityExeTable? _cities;
    private readonly NationTable? _nations;
    private readonly GoodsTrend _trend;

    public TradePost(TradeTable table, GoodsTable goods, MarketRates rates,
                     CityExeTable? cities, NationTable? nations, DiscoveryTable? discoveries = null)
    {
        _table = table;
        _goods = goods;
        _rates = rates;
        _cities = cities;
        _nations = nations;
        _trend = new GoodsTrend(discoveries);
    }

    public GoodsTable Goods => _goods;

    // ── 목록 ────────────────────────────────────────────────────────────────

    /// <summary>
    /// 그 도시의 특산품(<c>0x0042A030</c>) — 세워져 있고 파는 품목이어야 한다.
    /// </summary>
    /// <remarks>
    /// 원본은 <b>살아 있는</b> 도시 레코드 <c>+0x04</c> 의 비트 2(아직 안 세움)를 본다(<c>0x0042A038</c>).
    /// 식민 도시 스물셋은 이 비트를 켠 채 시작하고, 도시를 세우는 대본이 끈다
    /// (<c>0x0040A038</c> · <c>0x0040A074</c>: <c>and word [eax+4], 0xFFFB</c>). 그래서 EXE 첫값이 아니라
    /// 지금 서 있는지(<see cref="CityFounding.Standing"/>)로 가린다.
    /// <para>
    /// 비트 0(아는 도시)이 꺼져 있어도 -1 이다(<c>0x0042A034</c>). 이 비트를 켜는 것은 항해 중 시야 판정
    /// (<c>0x0048D98F</c>)뿐이라, 멀리 떨어진 내륙 도시(호르무즈 ← 사마르칸트 따위)는 알기 전까지 항구에
    /// 그 특산품이 안 들어온다. 유럽·지중해 101곳은 처음부터 알고(<see cref="CityExeTable.KnownAtStart"/>),
    /// 나머지는 배가 다가서며 안다(<see cref="Player.Knows"/>). 들어와 있는 도시는 다가서며 이미 알았다.
    /// </para>
    /// </remarks>
    public int SpecialOf(Player player, int city)
    {
        int kind = _table.SpecialOf(city);
        if (kind < 0 || !OnSale(player, kind)) return -1;
        if (!CityFounding.Standing(city, player.Date, player.ScriptedCities)) return -1;
        if (!Known(player, city)) return -1;
        return kind;
    }

    /// <summary>
    /// 도시정보 창에 늘어놓는 특산품(<c>0x004706C6</c>) — 제 것, 그 뒤로 딸린 내륙 도시 것. 둘 다 <see cref="SpecialOf"/>
    /// (<c>0x0042A030</c>)를 거쳐 판매 게이트 · 세움 · 아는 도시에 걸린 것은 빠진다(<c>0x004707CE</c> · <c>0x004708C9</c>).
    /// </summary>
    public List<int> ShownSpecials(Player player, int city)
    {
        var list = new List<int>();
        if (SpecialOf(player, city) is var own and >= 0) list.Add(own);
        foreach (int inland in _table.InlandOf(city))
            if (SpecialOf(player, inland) is var kind and >= 0) list.Add(kind);
        return list;
    }

    /// <summary>그 도시에 딸린 내륙 도시들(도시 표 <c>+0x10</c> · <c>+0x14</c>).</summary>
    public IReadOnlyList<int> InlandOf(int city) => _table.InlandOf(city);

    /// <summary>그 도시를 아는지 — 도시 레코드 <c>+0x04</c> 비트 0.</summary>
    private bool Known(Player player, int city) =>
        city == player.CityId || player.Knows(city) || (_cities?.KnownAtStart(city) ?? true);

    /// <summary>
    /// 그 도시가 파는 것(<c>0x00480CC0</c>). 교역소가 없는 곳이면 빈 목록이다.
    /// </summary>
    /// <remarks>
    /// 지역 공통품에서 <b>그 도시 특산품과 같은 종류는 빠지고 칸도 안 차지한다</b>
    /// (<c>0x0042A160</c>). 판매 게이트에 걸린 품목은 줄만 빠지고 칸은 그대로다(<c>0x00480D5C</c>).
    /// </remarks>
    public List<Row> RowsOf(Player player, int city)
    {
        var rows = new List<Row>();
        int region = _table.RegionOf(city);
        if (region < 0) return rows;

        var stock = StockOf(player, city);
        int special = SpecialOf(player, city);
        int cell = 0;
        foreach (int kind in _table.CommonOf(region))
        {
            if (kind == special) continue;
            if (cell >= TradeTable.CommonSlots) break;
            if (OnSale(player, kind))
                rows.Add(new Row(kind, city, cell, BuyPrice(player, city, kind), stock[cell]));
            cell++;
        }

        AddSpecial(player, city, city, rows);
        foreach (int inland in _table.InlandOf(city)) AddSpecial(player, inland, city, rows);
        return rows;
    }

    private void AddSpecial(Player player, int from, int here, List<Row> rows)
    {
        int kind = SpecialOf(player, from);
        if (kind < 0) return;
        // 특산품 줄은 대는 도시의 특산가(+0x14)를 기준가로 <b>그대로</b> 넘긴다(0x00480E3C · 0x00480ED5) —
        // 지역 기준가와 견주지 않는다. 값 셈은 이 도시(시세 · 문화권 · 상태)로 한다.
        int price = PriceOf(player, here, kind, _table.SpecialPriceOf(from)) * 3 / 2;
        rows.Add(new Row(kind, from, SpecialCell, price, StockOf(player, from)[SpecialCell]));
    }

    /// <summary>
    /// 그 교역품을 파는지 — 판매 게이트 <c>0x0058BAB0[교역품]</c>. 처음부터 켜졌거나 발견 대본(<c>01 15</c>)이 켰으면 참.
    /// </summary>
    public bool OnSale(Player player, int kind) => _table.OnSale(kind) || player.IsGoodsActive(kind);

    /// <summary>
    /// 남은 공급이 있는지(<c>0x00480F70</c>) — 흥정만 걸고 나갈 때 상인 말을 가른다.
    /// </summary>
    /// <remarks>
    /// 공통품 칸은 <b>판매 게이트와 상관없이</b> 다 더한다(<c>0x00480FCE</c>, <c>0x0042A100</c>). 제 특산품과
    /// 내륙 도시 특산품은 <c>0x0042A030</c> 을 거친 것만 더한다(<c>0x00480FFF</c> · <c>0x0048103E</c>).
    /// </remarks>
    public bool HasSupply(Player player, int city)
    {
        int region = _table.RegionOf(city);
        var stock = StockOf(player, city);
        int special = SpecialOf(player, city);
        int total = 0, cell = 0;
        if (region >= 0)
            foreach (int kind in _table.CommonOf(region))
            {
                if (kind == special) continue;
                if (cell >= TradeTable.CommonSlots) break;
                total += stock[cell++];
            }
        if (special >= 0) total += stock[SpecialCell];
        foreach (int inland in _table.InlandOf(city))
            if (SpecialOf(player, inland) >= 0) total += StockOf(player, inland)[SpecialCell];
        return total > 0;
    }

    /// <summary>
    /// 그 도시가 팔 것인데 <b>판매 게이트에 걸려</b> 아직 안 파는 교역품들 — 공통품, 제 특산품, 딸린 내륙 도시 특산품.
    /// 발견 대본(<c>01 15</c>)이 켜 주기 전에는 줄이 안 선다. 상인이 까닭을 일러 줄 때 쓴다(원본에 없는 말).
    /// </summary>
    public List<int> LockedOf(Player player, int city)
    {
        var kinds = new List<int>();
        void Add(int kind)
        {
            if (kind >= 0 && !OnSale(player, kind) && !kinds.Contains(kind)) kinds.Add(kind);
        }

        int region = _table.RegionOf(city);
        if (region >= 0)
            foreach (int kind in _table.CommonOf(region)) Add(kind);
        Add(_table.SpecialOf(city));
        foreach (int inland in _table.InlandOf(city)) Add(_table.SpecialOf(inland));
        return kinds;
    }

    /// <summary>그 도시에 교역소 물건이 하나라도 있는지.</summary>
    public bool HasGoods(Player player, int city) => RowsOf(player, city).Count > 0;

    // ── 값 ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// 그 도시에서 그 교역품을 팔 때 받는 값(<c>0x00480890</c>).
    /// </summary>
    /// <remarks>
    /// <code>
    ///   기준가 = 교역품 표[지역]
    ///   그 도시 특산품이면        기준가 = min(기준가, 도시 특산가)        0x480530
    ///   연결 내륙도시 특산품이면  기준가 = min(기준가, 그 도시 특산가)     0x480560
    ///   금·은(분류 2)             값 = 기준가                             시세를 안 곱한다
    ///   향신료·커피·담배·카카오·차  기준가를 햇수로 비튼 뒤 시세           0x4805D0 · 0x4807E0
    ///   그 밖                     값 = 기준가 x 시세 / 100 (0 이면 1)     0x429DC0
    ///   끝으로                    도시 상태 보정, 1 밑이면 1              0x480290
    /// </code>
    /// cds95-mod 가 리스본에서 대 본 값: 시세 130 · 대포 155 → 매각 201 · 구입 301.
    /// </remarks>
    public int SellPrice(Player player, int city, int kind)
    {
        int basis = _table.BasePrice(_table.RegionOf(city), kind);
        if (SpecialOf(player, city) == kind) basis = Math.Min(basis, _table.SpecialPriceOf(city));
        foreach (int inland in _table.InlandOf(city))
            if (SpecialOf(player, inland) == kind)
            {
                basis = Math.Min(basis, _table.SpecialPriceOf(inland));
                break;
            }
        return PriceOf(player, city, kind, basis);
    }

    /// <summary>
    /// 기준가를 받은 매각가 셈(<c>0x00480890</c> 에 기준가를 넘긴 길, <c>0x00480A44</c> 부터) — 특산가 min 은 건너뛴다.
    /// </summary>
    private int PriceOf(Player player, int city, int kind, int basis)
    {
        if (_goods.Find(kind) is not { } goods) return Math.Max(1, basis);

        int price;
        if (goods.Category == PreciousCategory) price = basis;
        else
        {
            if (_trend.Moves(goods))
                basis = _trend.Adjust(player, _cities?.CultureOf(city) ?? -1, goods, basis);
            price = (int)((long)basis * _rates.Of(city) / MarketRates.Par);
            if (basis > 0 && price < 1) price = 1;
        }
        // 교역품 값 배율과 교역품별 시세(모드) — 금 · 은도 그 물건 시세는 탄다(도시 물가는 원본처럼 안 탄다).
        long scaled = (long)price * Local.Settings.GameSettings.GoodsPriceScale;
        if (Local.Settings.GameSettings.GoodsMarkets)
            scaled = scaled * player.GoodsRateOf(city, kind) / MarketRates.Par * GlutPct(player, city, kind) / 100;
        price = (int)Math.Clamp(scaled, 1, int.MaxValue);

        price = CityState.Adjust(_rates.StateOf(city), goods, price);
        return Math.Max(1, price);
    }

    /// <summary>그 도시 상태.</summary>
    public int StateOf(int city) => _rates.StateOf(city);

    /// <summary>
    /// 풀린 개수로 깎는 값(%) — 모드 「교역품별 시세」. 그 도시에 판 개수(<see cref="Player.GoodsSoldOf"/>)가
    /// 소화량(재고 한도 x 5 — 규모 2 인 아테네는 500, 규모 4 인 리스본은 1750)만큼 쌓이면 값이 절반이 된다(요청).
    /// <code>
    ///   값(%) = 100 x 소화량 / (소화량 + 판 개수)          ; 10 밑으로는 안 내려간다
    /// </code>
    /// 판 개수는 달마다 1/6 씩 줄어 값이 돌아온다(<see cref="Player.DecayGoodsSold"/>).
    /// </summary>
    public int GlutPct(Player player, int city, int kind)
    {
        int sold = player.GoodsSoldOf(city, kind);
        if (sold <= 0) return 100;
        long room = GlutRoom(city);
        return (int)Math.Max(MinGlutPct, 100 * room / (room + sold));
    }

    /// <summary>값이 절반이 되는 판 개수 — 규모의 재고 한도(<see cref="StockCaps"/>) x 5.</summary>
    public int GlutRoom(int city) => StockCaps[Math.Clamp(_cities?.ScaleOf(city) ?? 0, 0, StockCaps.Length - 1)] * 5;

    /// <summary>풀린 개수로 깎이는 바닥(%).</summary>
    private const int MinGlutPct = 10;

    // ── 회화 ────────────────────────────────────────────────────────────────

    /// <summary>
    /// 돈벌이 이야기 거리(<c>0x004801D0</c>) — 판매 게이트가 켜진 교역품 가운데 이 도시 상태로 값이 <b>오르는</b> 것
    /// (보정에 100 을 넣어 100 보다 크게 나오는 것) 하나를 고른다. 없으면 null.
    /// </summary>
    public GoodsTable.Goods? TipOf(Player player, int city, Random random)
    {
        int state = _rates.StateOf(city);
        var hot = _goods.Items.Where(g => OnSale(player, g.Id) && CityState.Adjust(state, g, 100) > 100).ToList();
        return hot.Count == 0 ? null : hot[random.Next(hot.Count)];
    }

    /// <summary>
    /// 특산품 자랑의 갈래(<c>0x00481AEB</c>) — 도시 번호와 (해-1480)/8 을 씨로 삼아 0~3 을 굴린다.
    /// 같은 도시에서는 8년 동안 같은 말이 나온다.
    /// </summary>
    /// <remarks>
    /// 게임 주사위(<see cref="GameRandom"/>)라야 원본과 같은 갈래가 나온다 — <c>srand</c>(<c>0x004B7BFB</c>) 뒤
    /// <c>rand % 4</c>(<c>0x004B7C0F</c>)다. <see cref="Random"/> 으로 굴리던 때는 같은 도시 같은 해에 딴 말이 나왔다.
    /// 원본은 굴린 뒤 씨를 되돌려 놓는데(<c>0x00481B27</c>) 우리는 새로 지어 쓰므로 흔들 것이 없다.
    /// </remarks>
    public static int BoastKind(int city, int year) =>
        new GameRandom(city + (year - 1480) / 8).Next(4);

    /// <summary>구입 단가 — 매각가의 3/2.</summary>
    public int BuyPrice(Player player, int city, int kind) => SellPrice(player, city, kind) * 3 / 2;

    /// <summary>한 개 무게.</summary>
    public int WeightOf(int kind) => _goods.Find(kind)?.Weight ?? 0;

    /// <summary>새로 산 짐의 기한(날) — 수명 x 30(<c>0x004B5910</c>). 표에 없으면 안 썩는다.</summary>
    public int FreshShelfOf(int kind) => _goods.Find(kind)?.FreshShelf ?? Player.NeverSpoils;

    /// <summary>
    /// 실은 짐 한 칸의 매각 단가 — <b>썩었으면(기한 0) 0 닢</b>이다(<c>0x004810BC</c>). 덜 썩었다고 깎이지는 않는다.
    /// </summary>
    public int SellPriceOf(Player player, int city, Player.Cargo cargo) =>
        cargo.Spoiled ? 0 : SellPrice(player, city, cargo.Kind);

    /// <summary>교역품 이름.</summary>
    public string NameOf(int kind) => _goods.Find(kind)?.Name ?? "?";

    // ── 재고 ────────────────────────────────────────────────────────────────

    /// <summary>재고를 적은 달을 가리는 값.</summary>
    private static int MonthKey(DateTime date) => date.Year * 12 + date.Month;

    /// <summary>
    /// 그 도시 재고 칸. 이번 달에 손대지 않은 도시는 한도까지 차 있다 —
    /// 원본은 매달 1일에 재고를 통째로 한도로 되돌린다(<c>0x0042A280</c>).
    /// </summary>
    public int[] StockOf(Player player, int city) =>
        player.TradeStock.TryGetValue(city, out var cells) && cells[MonthCell] == MonthKey(player.Date)
            ? [.. cells]
            : FullStock(player, city);

    /// <summary>
    /// 한도까지 찬 재고 — 공통품은 규모로, 특산품은 등급으로 표를 탄다(<c>0x004299A0</c>).
    /// 원본은 특산품이 등급만 타서 투자로 도시가 자라도 그대로다. 우리는 등급과 규모 가운데 큰 쪽을 탄다(요청).
    /// <para>
    /// 내륙 도시(톨레도 · 카노 · 예루살렘 따위)는 투자할 교역소가 없어 그 특산품 재고를 키울 길이 없었다(제보 #103).
    /// 그래서 끼고 있는 항구가 <b>처음보다 자란 칸 수</b>만큼 내륙 특산품 등급도 올린다 — 세비야를 두 칸 키우면
    /// 톨레도 대포가 두 칸 는다. 항구를 여럿 끼면 가장 많이 자란 항구를 따른다.
    /// </para>
    /// </summary>
    private int[] FullStock(Player player, int city)
    {
        var cells = new int[Player.TradeStockCells];
        int scale = _cities?.ScaleOf(city) ?? 0;
        int common = Cap(scale);
        for (int i = 0; i < TradeTable.CommonSlots; i++) cells[i] = common;
        cells[SpecialCell] = _table.SpecialOf(city) >= 0
            ? Cap(Math.Max(_table.SpecialGradeOf(city) + HarborGrowth(city), scale)) : 0;
        cells[MonthCell] = MonthKey(player.Date);
        return cells;
    }

    /// <summary>그 내륙 도시를 끼고 있는 항구들이 처음 규모보다 자란 칸 수 가운데 가장 큰 것. 항구가 없거나 안 자랐으면 0.</summary>
    private int HarborGrowth(int inland)
    {
        if (_cities == null) return 0;
        int best = 0;
        foreach (int harbor in _table.HarborsOf(inland))
            best = Math.Max(best, _cities.ScaleOf(harbor) - _cities.StartScaleOf(harbor));
        return best;
    }

    private static int Cap(int index) => StockCaps[Math.Clamp(index, 0, StockCaps.Length - 1)];

    /// <summary>그 도시 재고 칸에서 뺀다(<c>0x00481100</c>). 0 밑으로는 안 내려간다.</summary>
    private void Take(Player player, int city, int cell, int count)
    {
        var cells = StockOf(player, city);
        cells[cell] = Math.Max(0, cells[cell] - count);
        player.SetTradeStock(city, cells);
    }

    // ── 사고팔기 ─────────────────────────────────────────────────────────────

    /// <summary>한 번의 [결정] 이 할 일.</summary>
    /// <param name="Buys">살 줄과 수량.</param>
    /// <param name="Sells">팔 짐 칸과 수량.</param>
    /// <param name="Pct">흥정으로 깎인 값(%). 100 이면 제값.</param>
    /// <param name="Total">흥정으로 깎인 <b>총액</b>. 없으면 단가 x 수량의 합이다.</param>
    public sealed record Deal(IReadOnlyList<(Row Row, int Count)> Buys,
                              IReadOnlyList<(int Slot, int Count)> Sells, int Pct = 100, int? Total = null);

    public enum Outcome { Ok, Nothing, NotEnoughGold, HoldFull, TooHeavy, NoSlot, NoSupply }

    /// <summary>흥정이 걸린 단가. 1 닢 밑으로는 안 내려간다.</summary>
    public static int Discounted(int price, int pct) =>
        price <= 0 ? price : Math.Max(1, price * pct / 100);

    /// <summary>살 것의 총액.</summary>
    public static int CostOf(Deal deal) =>
        deal.Total ?? deal.Buys.Sum(b => b.Count * Discounted(b.Row.Price, deal.Pct));

    /// <summary>
    /// 흥정에 한 번 이길 때마다 <b>총액</b>이 95% 가 된다(<c>0x00481287</c> — <c>x95 / 100</c>, 최소 1).
    /// </summary>
    public static int Haggled(int total, int wins)
    {
        for (int i = 0; i < wins && total > 0; i++) total = Math.Max(1, total * BargainPct / 100);
        return total;
    }

    /// <summary>「값을 깎는다」를 누를 때마다 오르는 악명(<c>0x00481274</c> 의 <c>0x004697C0(1, 1)</c>).</summary>
    public const int HaggleInfamy = 1;

    /// <summary>세 번째에 이겨 거래가 서면 더 오르는 악명(<c>0x004812E4</c> 의 <c>0x004697C0(1, 3)</c>).</summary>
    public const int HaggleWinInfamy = 3;

    /// <summary>팔 것의 총액 — 매각가는 원산지와 상관없이 이 도시 값이다.</summary>
    public int GainOf(Player player, int city, Deal deal) =>
        deal.Sells.Sum(s => s.Slot >= 0 && s.Slot < player.CargoHold.Count
                                ? s.Count * SellPriceOf(player, city, player.CargoHold[s.Slot]) : 0);

    /// <summary>
    /// 거래를 따져 본다 — 먼저 팔고(번 돈으로 산다) 그 다음 산다. 아무것도 바꾸지 않는다.
    /// </summary>
    public Outcome Check(Player player, int city, Deal deal)
    {
        if (deal.Buys.All(b => b.Count <= 0) && deal.Sells.All(s => s.Count <= 0)) return Outcome.Nothing;
        if (deal.Buys.Any(b => b.Count > b.Row.Supply)) return Outcome.NoSupply;

        int count = player.LoadedBarrels, weight = player.LoadedWeight;
        var kinds = player.CargoHold.Select(c => (c.Kind, c.Origin, c.Count, c.Shelf)).ToList();
        foreach (var (slot, n) in deal.Sells)
        {
            if (slot < 0 || slot >= kinds.Count || n <= 0) continue;
            count -= n;
            weight -= n * player.CargoHold[slot].UnitWeight;
            kinds[slot] = kinds[slot] with { Count = kinds[slot].Count - n };
        }
        kinds.RemoveAll(k => k.Count <= 0);
        foreach (var (row, n) in deal.Buys)
        {
            if (n <= 0) continue;
            count += n;
            weight += n * WeightOf(row.Kind);
            // 기한이 다르면 딴 칸이다 — 새로 사는 것은 기한이 가득이다.
            int fresh = FreshShelfOf(row.Kind);
            if (!kinds.Any(k => k.Kind == row.Kind && k.Origin == row.Origin && k.Shelf == fresh))
                kinds.Add((row.Kind, row.Origin, n, fresh));
        }
        // 막는 차례는 게임(<c>0x00415B11</c>)의 차례 그대로다 — 품목 수 · 무게 · 자리 · 돈이고,
        // <b>돈이 맨 끝</b>이다. 짐이 안 들어가면 돈은 보지도 않는다.
        if (kinds.Count > Player.CargoSlots) return Outcome.NoSlot;
        // 이미 넘친 배(폭풍으로 배를 잃은 뒤)가 짐을 <b>줄이는</b> 거래는 아직 넘쳐도 받는다 — 안 그러면 팔아서 비울 수가 없다(버그 리포트 #157).
        if (player.Overweight(weight) && weight >= player.LoadedWeight) return Outcome.TooHeavy;
        if (count > player.Capacity && count >= player.LoadedBarrels) return Outcome.HoldFull;
        if ((long)player.Gold + GainOf(player, city, deal) < CostOf(deal)) return Outcome.NotEnoughGold;
        return Outcome.Ok;
    }

    /// <summary>거래를 한다(<c>0x00481430</c>). 따져 보아 안 되면 아무것도 안 바꾼다.</summary>
    /// <remarks>
    /// 판 것은 그 도시 재고에 <b>안 더한다</b> — 원본도 그렇다. 대신 오간 돈이 시세를 민다.
    /// <code>
    ///   순지출 = 산 돈 - 번 돈
    ///   시세  += clamp(순지출 / (200 x (5 x 규모 + 10)), -50, 50)      ; 1~250
    /// </code>
    /// 사면 오르고 팔면 내린다 — 규모 4 인 리스본은 순지출 6만 닢에 10 오른다.
    /// </remarks>
    public Outcome Apply(Player player, int city, Deal deal)
    {
        var why = Check(player, city, deal);
        if (why != Outcome.Ok) return why;

        int gain = GainOf(player, city, deal);
        // 교역품별 시세가 쓸 물건마다의 판 돈 — 짐 칸이 빠지기 전에 센다.
        var sold = deal.Sells
            .Where(s => s.Count > 0 && s.Slot >= 0 && s.Slot < player.CargoHold.Count)
            .Select(s => (Kind: player.CargoHold[s.Slot].Kind, Money: (long)s.Count * SellPriceOf(player, city, player.CargoHold[s.Slot])))
            .ToList();
        var soldCounts = deal.Sells
            .Where(s => s.Count > 0 && s.Slot >= 0 && s.Slot < player.CargoHold.Count)
            .Select(s => (Kind: player.CargoHold[s.Slot].Kind, s.Count))
            .ToList();
        // 뒤 칸부터 판다 — 다 판 칸이 빠지며 당겨져도 앞 번호가 안 어긋난다.
        foreach (var (slot, n) in deal.Sells.Where(s => s.Count > 0).OrderByDescending(s => s.Slot))
            player.UnloadCargo(slot, n);
        player.Earn(gain);

        int cost = CostOf(deal);
        // 짐에 적어 둘 한 개 산 값 — 흥정으로 총액이 깎였으면 줄마다 같은 비율로 나눠 진다.
        long listed = deal.Buys.Where(b => b.Count > 0).Sum(b => (long)b.Count * Discounted(b.Row.Price, deal.Pct));
        foreach (var (row, n) in deal.Buys)
        {
            if (n <= 0) continue;
            long line = (long)n * Discounted(row.Price, deal.Pct);
            if (listed > 0 && cost != listed) line = line * cost / listed;
            int unit = (int)Math.Max(1, (line + n / 2) / n);   // 0 은 「모름」이다
            player.LoadCargo(row.Kind, n, row.Origin, WeightOf(row.Kind), FreshShelfOf(row.Kind), unit);
            Take(player, row.Origin, row.Cell, n);
        }
        player.SetGold(player.Gold - cost);

        int scale = _cities?.ScaleOf(city) ?? 0;
        // 값 배율만큼 나눠 시세가 움직이는 폭은 원본과 같게 둔다.
        long per = 200L * (5 * scale + 10) * Local.Settings.GameSettings.GoodsPriceScale;
        if (Local.Settings.GameSettings.GoodsMarkets)
        {
            // 교역품별 시세 — 물건마다 (산 돈 - 판 돈)으로 그 물건 시세만 민다. 도시 물가는 안 건드린다.
            var net = new Dictionary<int, long>();
            foreach (var (row, n) in deal.Buys.Where(b => b.Count > 0))
                net[row.Kind] = net.GetValueOrDefault(row.Kind) + (long)n * Discounted(row.Price, deal.Pct);
            foreach (var (kind, money) in sold)
                net[kind] = net.GetValueOrDefault(kind) - money;
            // 판 개수를 센다 — 그 도시에 많이 풀릴수록 값이 내려간다(GlutPct).
            foreach (var (slot, n) in soldCounts) player.AddGoodsSold(city, slot, n);
            foreach (var (kind, money) in net)
            {
                int move = (int)Math.Clamp(money / per, -MaxRateStep, MaxRateStep);
                if (move != 0) player.SetGoodsRate(city, kind, player.GoodsRateOf(city, kind) + move);
            }
            return Outcome.Ok;
        }
        int step = (int)Math.Clamp((cost - gain) / per, -MaxRateStep, MaxRateStep);
        if (step != 0) _rates.Set(city, Math.Clamp(_rates.Of(city) + step, MinRate, MaxRate));
        return Outcome.Ok;
    }

    // ── 흥정 ────────────────────────────────────────────────────────────────

    /// <summary>
    /// 흥정 메뉴가 뜨는지(<c>0x00481400</c>) — 값이 있고, 그 도시를 가진 <b>나라의 말</b>이 2 이상.
    /// </summary>
    /// <remarks>
    /// 원본은 주인공 · 부관(<c>0x0047CC60(0, 0)</c>) · 통역(<c>0x0047CC60(3, 0)</c>) 셋 가운데 가장 높은 수준을
    /// 본다(<c>0x00468FE0</c>).
    /// </remarks>
    /// <param name="crewTongue">
    /// 부관·통역 가운데 그 언어(나라 표 언어 번호)를 가장 잘하는 수준. 없으면 주인공 것만 본다.
    /// </param>
    public bool CanBargain(Player player, int city, int cost, Func<int, int>? crewTongue = null)
    {
        if (cost <= 0 || _cities == null || _nations?.Find(_cities.NationOf(city)) is not { } nation)
            return false;
        int language = nation.Language;
        if (language < 0 || language >= Skill.Languages.Length) return false;
        int best = Math.Max(player.TongueOf(Skill.Languages[language]), crewTongue?.Invoke(language) ?? 0);
        return best >= BargainTongue;
    }

    /// <summary>
    /// 한 번 깎아 본다(<c>0x00481330</c>) — 회계 자리로 확률표를 고른다.
    /// </summary>
    /// <param name="mateAccounting">
    /// 부관(부하 첫 자리)의 회계. 제독 것보다 크면 <b>그것을 쓴다</b>
    /// (<c>0x00481330</c> 이 <c>0x0047CC60(0, 0)</c> → <c>0x00468F40(부관, 9)</c> 와 견준다).
    /// 부관이 없으면 −1 을 넘긴다.
    /// </param>
    public static bool RollBargain(Player player, Random random, int mateAccounting = -1)
    {
        int best = Math.Max(player.LevelOf(Skill.Names[Skill.Accounting]), mateAccounting);
        int level = Math.Clamp(best, 0, BargainOdds.Length - 1);
        return random.Next(100) < BargainOdds[level];
    }

    /// <summary>상인 대사(<c>0x00481380</c>). 성공 대사만 깎인 값을 받는다.</summary>
    public static string BargainLine(bool ok, int tries, int price) =>
        (ok, Math.Clamp(tries, 0, 2)) switch
        {
            (true, 0) => $"으음, 그래 좋소. 금화 {price}닢에 타협해 봅시다.",
            (true, 1) => $"어쩔 수 없군. 금화 {price}닢에 어떤가?",
            (true, _) => $"카-앗. 곤란하군! 금화 {price}닢! 이 이상은 무리라네!",
            (false, 0) => "무리한 얘기다. 이 가격에 봐 주게.",
            (false, 1) => "이쪽은 바쁘다네. 살 마음이 없으면 돌아가게.",
            _ => "구두쇠에게는 팔 마음 없네! 두번 다시 오지 말게!",
        };

    /// <summary>흥정만 걸고 안 사고 나갈 때(<c>0x005328C0</c>).</summary>
    public const string QuitLine = "날 바보 취급하는 건가? 살 건지 안 살 건지 빨리하게!";

    /// <summary>
    /// 상인이 물건을 거둬 간다(<c>0x00481190</c>) — 목록 줄마다 공급량의 pct% 를 그 도시 재고에서 뺀다.
    /// </summary>
    public void CutSupply(Player player, int city, int pct)
    {
        foreach (var row in RowsOf(player, city))
        {
            int cut = row.Supply * pct / 100;
            if (cut > 0) Take(player, row.Origin, row.Cell, cut);
        }
    }
}
