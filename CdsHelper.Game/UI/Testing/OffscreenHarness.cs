using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CdsHelper.Game.Local.Helpers;
using CdsHelper.Game.Local.Settings;
using CdsHelper.Game.UI.Views;
using CdsHelper.Support.Local.Helpers;

namespace CdsHelper.Game.UI.Testing;

/// <summary>
/// <b>화면 밖 시험 장치</b> — 게임 창을 사람 화면 밖에서 띄우고, 바로 바다로 들이고, 화면을 PNG 로 떠 준다.
/// </summary>
/// <remarks>
/// 스위치는 모두 환경 변수다(<see cref="OffscreenTest"/>). 하나도 없으면 <see cref="Prepare"/> · <see cref="Attach"/> 가
/// 아무것도 안 한다 — 게임을 그냥 켜면 예전과 같다.
/// <code>
///   창 자리        CDS_OFFSCREEN=1 이면 (-8000, -8000) 에 포커스 · 작업 표시줄 단추 없이. 이 실(UI 스레드)의 창은
///                  아예 활성이 안 된다(CBT 훅) — 대화 창이 Activate() 로 사람의 포커스를 뺏지 않고, 커서도 배를 안 몬다.
///   스냅샷         창에 PostMessage(0x8001) → OffscreenTest.SnapshotPath(%TEMP% 또는 CDS_SAVEDIR 의 cds_snapshot.png).
///                  WPF 화면(RenderTargetBitmap) 위에 지도 칸(D3D 스왑체인 백버퍼)과 딸린 창(도시 화면 · 대화 창)을 겹쳐 그린다.
///   바로 시작      CDS_START=sea:&lt;도시&gt;:&lt;선체 key&gt; (+ CDS_HEADING · CDS_SAIL) — WorldMapWindow.StartAtSeaForTest.
///                  CDS_START=land:&lt;도시&gt;:&lt;선체 key&gt;:&lt;x&gt;:&lt;y&gt; — 말을 그 칸에 세운다(발견물 자리 사건 밟기, StartAshoreForTest).
///   버그 리포트 창 CDS_DIALOG=bugreport — 왼쪽 위 메뉴로 연 것처럼 띄운다(그동안 배 · 말이 서는지 본다).
///   내 리포트 창   CDS_DIALOG=mybugs — 버그 리포트의 「내 리포트」 창을 띄운다(받는 곳은 CDS_STATS_URL).
///   개발 창       CDS_DIALOG=dev:&lt;탭&gt; — 개발 창을 그 탭(「에디터」 따위)으로 띄운다.
///   추가 발견물   CDS_DIALOG=userdiscovery[:&lt;탭&gt;] — 커스텀 발견물 창을 그 탭(「아이템」 따위)으로 띄운다. CDS_ITEMPIC=&lt;그림&gt; 이면 아이템 그림 칸에 올린다.
///   함대 창       CDS_DIALOG=fleet[:&lt;함대&gt;] · seapick[:&lt;해전 줄&gt;] — 함대 창 · 「[해전]」 줄 짓는 창을 띄운다.
///   일기토 넣기   CDS_DIALOG=duelpick[:&lt;일기토 줄&gt;] — 「[일기토]」 줄 짓는 창을 띄운다.
///   모드 창       CDS_DIALOG=mod[:찾는 말] — 모드 창을 띄우고 찾기 칸에 그 말을 넣는다.
///   누적 캐릭터    CDS_DIALOG=acc[:del:&lt;자리&gt;][,hide:&lt;자리&gt;] — 누적 캐릭터를 등장시킨 게임으로 두고 누적 캐릭터 창을 띄운다(지우기 · 등장 안 함).
///   인물 이동 성문 CDS_DIALOG=personmove-gate:&lt;도시&gt; — 도시에 들어가 인물 이동 창을 띄운 채 성문으로 나서고 닫는다(묻는 중 · 멈춤이 남는지).
///   대사 중 출항   CDS_DIALOG=navgreet:&lt;도시&gt;:&lt;목적지&gt;[:sea|calm] — 걸어서(sea · calm 이면 배로, calm 은 대사 없이) 도시에 들어 부관 대사가 떠 있는 채로 네비게이션처럼 출항한다.
///   매매 창       CDS_DIALOG=trade:&lt;도시&gt; — 그 도시 교역소 매매 창을 짐 셋을 실은 채 띄운다.
///   스폰서 일람    CDS_DIALOG=patrons[:&lt;명&gt;][:story:&lt;명&gt;][:year:&lt;해&gt;][:city:&lt;도시&gt;] — 후원자를 만난 것으로 두고 일람을 띄워 휠 · 글쇠 · 굴림대로 굴려 본다.
///   후원자 정보    CDS_DIALOG=patroninfo:&lt;이름&gt; — 그 후원자의 정보 창을 띄우고 patroninfo.png 로 찍는다.
///   도서관 서가    CDS_DIALOG=library:&lt;도시&gt;[:menu[:&lt;글쇠&gt;]] — 서가를 띄우고, menu 면 오른쪽 단추로 「서적 선택」을 낸다.
///   미니 게임 프레임 CDS_DIALOG=minigame:&lt;fish|cube|none&gt;[:city:&lt;도시&gt;][:secs:&lt;초&gt;] — 미니 게임을 띄워 두고 WPF · 지도 프레임과 그림이 바뀐 틈을 잰다.
///   커서 조타     CDS_DIALOG=steer:&lt;도시&gt;[:dir:&lt;0~7&gt;][:dist:&lt;칸&gt;][:assist:&lt;0|1&gt;][:speed:&lt;곱&gt;] — 커서를 항구 위에 둔 것처럼 몰아 입항 물음까지 걸린 초를 잰다.
///   타이틀 글쇠    CDS_TITLE=Down,Enter — 타이틀에서 1초 간격으로 누른다(LOAD GAME). CDS_AUTOKEY=Enter 면 새로 뜬 창마다 글을 적고 그 글쇠를 보낸다.
///   찍고 끄기      CDS_SHOT=&lt;png&gt;:&lt;초&gt;[;&lt;png&gt;:&lt;초&gt;…] — 창이 뜬 지 그 초에 찍고, 마지막 것을 찍으면 창을 닫는다.
/// </code>
/// 무엇을 했는지는 <c>OffscreenTest.OutputFolder\cds_test.log</c> 에 한 줄씩 적는다. 창 핸들은 <see cref="OffscreenTest.HwndFile"/>.
///
/// 못 찍는 것: WPF <c>Popup</c>(좌표 상자 · 미니맵 · 비 · 눈 — 어차피 창이 활성일 때만 뜬다)과 딴 실의 창(불러오는 쪽지).
/// </remarks>
public static class OffscreenHarness
{
    /// <summary>화면 밖 창 자리(DIP). duel-dx 와 같은 값이다.</summary>
    public const double OffscreenLeft = -8000, OffscreenTop = -8000;

    /// <summary>스냅샷 때 지도 프레임을 기다리는 끝 — 지도가 안 돌면(타이틀) 이만큼 뒤 WPF 화면만 뜬다.</summary>
    private static readonly TimeSpan GrabWait = TimeSpan.FromSeconds(1.5);

    /// <summary>
    /// 창을 띄우기 <b>전에</b> 부른다 — 화면 밖 자리 · 포커스 안 뺏기 · 작업 표시줄 단추 없음을 건다.
    /// <c>CDS_OFFSCREEN</c> 이 없으면 아무것도 안 한다.
    /// </summary>
    public static void Prepare(Window window)
    {
        if (!OffscreenTest.Enabled) return;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = OffscreenLeft;
        window.Top = OffscreenTop;
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        BlockActivation();
    }

    /// <summary>
    /// 게임 창에 시험 장치를 붙인다 — 스냅샷 메시지, 창 핸들 파일, 바로 시작, 찍고 끄기. 창을 띄우기 전에 부른다.
    /// 훅이 하나도 없으면(<see cref="OffscreenTest.Any"/>) 아무것도 안 한다.
    /// </summary>
    public static void Attach(WorldMapWindow window)
    {
        if (!OffscreenTest.Any) return;

        window.SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(window).Handle;
            HwndSource.FromHwnd(handle)?.AddHook((IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
            {
                if (msg != OffscreenTest.SnapshotMessage) return IntPtr.Zero;
                handled = true;
                Save(window, OffscreenTest.SnapshotPath, null);
                return IntPtr.Zero;
            });
            try
            {
                Directory.CreateDirectory(OffscreenTest.OutputFolder);
                File.WriteAllText(OffscreenTest.HwndFile, handle.ToInt64().ToString());
            }
            catch (Exception ex) { Log($"창 핸들을 적지 못했다 — {ex.Message}"); }
            Log($"창 {handle.ToInt64()} · 화면 밖 {OffscreenTest.Enabled} · 소리 끔 {OffscreenTest.Muted} · 자료 {UserDataFolder.Roaming}");
        };

        // 창의 OnLoaded(게임 폴더 · 그림 · 타이틀)가 다 돈 뒤에 — 그 처리기가 먼저 걸려 있다.
        window.Loaded += (_, _) => window.Dispatcher.BeginInvoke(() =>
        {
            if (OffscreenTest.Start is { } start) RunStart(window, start);
            // CDS_NAV=<도시> — 바로 시작한 뒤 네비게이션으로 그 도시에 자동항해를 걸고, 1초마다 배 자리 · 끝 · 뜬 창을 적는다.
            if (Environment.GetEnvironmentVariable("CDS_NAV") is { } nav && int.TryParse(nav, out int navCity))
                RunNav(window, navCity);
            ScheduleShots(window);
            // CDS_TITLE=Down,Enter — 타이틀에서 그 글쇠들을 1초 간격으로 누른다(LOAD GAME · CONTINUE 따위).
            // CDS_AUTOKEY=Enter — 새로 뜬 창마다 그 글을 기록에 적고, 그 글쇠를 한 번 보낸다(목록은 맨 위 칸 · 물음은 「예」).
            if (Environment.GetEnvironmentVariable("CDS_TITLE") is { Length: > 0 } title) RunTitleKeys(window, title);
            // CDS_DIALOG=bugreport — 왼쪽 위 메뉴로 연 것처럼 버그 리포트 창을 띄운다. 닫힐 때까지 돌아오지 않는다.
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") == "bugreport")
                window.Dispatcher.BeginInvoke(() =>
                {
                    Log("버그 리포트 창을 띄운다");
                    window.OpenBugReportForTest();
                    Log("버그 리포트 창이 닫혔다");
                }, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=personmove-gate:<도시> — 그 도시에 들어가 인물 이동 창을 띄운 채 성문으로 나서고 닫는다(버그 리포트 #44).
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") is { } gate && gate.StartsWith("personmove-gate:")
                && int.TryParse(gate["personmove-gate:".Length..], out int gateCity))
                window.Dispatcher.BeginInvoke(() => window.PersonMoveGateForTest(gateCity, Log), DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=navgreet:<도시>:<목적지>[:sea|calm] — 부관 대사가 떠 있는 채로 출항한다(버그 리포트 #160 · #161).
            if (Environment.GetEnvironmentVariable("CDS_DIALOG")?.Split(':') is ["navgreet", var greetCity, var greetGoal, .. var greetBy]
                && int.TryParse(greetCity, out int greetAt) && int.TryParse(greetGoal, out int greetTo))
                window.Dispatcher.BeginInvoke(() => window.NavDuringGreetForTest(greetAt, greetTo, greetBy is [var by] ? by : "", Log), DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=sound — 효과음 하나를 내고 배경음악이 도는 동안 소리 진단(버그 리포트에 싣는 것)을 2초마다 다섯 번 적는다.
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") == "sound")
            {
                int left = 5;
                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                timer.Tick += (_, _) =>
                {
                    SoundBank.Current?.Play(SoundBank.AnchorPart);
                    Log("소리 " + string.Join(" | ", SoundDiagnostics.Collect().Select(p => $"{p.Key}={p.Value}")));
                    if (--left == 0) timer.Stop();
                };
                timer.Start();
            }
            // CDS_DIALOG=storm — 바로 시작한 바다에서 폭풍 장면을 돌리고, 앞뒤와 도는 동안 소리 진단(장치 음량 · 앱 음량 · 곡)을 적는다(버그 리포트 #45).
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") == "storm")
                window.Dispatcher.BeginInvoke(() =>
                {
                    void Sound(string when) => Log($"소리 {when} " + string.Join(" | ", SoundDiagnostics.Collect().Select(p => $"{p.Key}={p.Value}")));
                    Sound("폭풍 앞");
                    var during = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                    during.Tick += (_, _) => Sound("폭풍 중");
                    during.Start();
                    window.StormSceneForTest();
                    during.Stop();
                    Sound("폭풍 뒤");
                    var after = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                    int left = 3;
                    after.Tick += (_, _) => { Sound("폭풍 뒤 " + (4 - left) * 2 + "초"); if (--left == 0) after.Stop(); };
                    after.Start();
                }, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=landbattle-sound — 육상전이 곡을 다루는 차례(전투 곡 → 끝맺음 숨죽임 → 듣던 곡)와 해전 · 일기토의 승패 소리
            // 멈춤(Pause → Resume)을 그대로 밟으며 1초마다 곡 상태 · 장치 음량 자취를 적는다(버그 리포트 #46 · #47). 흐름이 끊기면 State 가 Idle 이 된다.
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") == "landbattle-sound")
                window.Dispatcher.BeginInvoke(() =>
                {
                    var bgm = window.CurrentGame.Bgm;
                    void Sound(string when) => Log($"소리 {when} bgm={bgm.Describe()} | device={SoundDiagnostics.Collect()["device"]}"
                                                   + $" | deviceChanges={SoundDiagnostics.Collect()["deviceChanges"]}");
                    int was = bgm.Track;
                    var steps = new (string Name, Action Act)[]
                    {
                        ("육상전 시작(전투 곡)", () => bgm.Play(BgmPlayer.BattleTrack)),
                        ("싸우는 중", () => { }),
                        ("끝맺음(숨죽임 · 알림 창)", () => bgm.Hush()),
                        ("알림 창 1초", () => { }),
                        ("알림 창 2초", () => { }),
                        ("육상전 끝(듣던 곡)", () => LandBattleScene.RestoreMusic(bgm, was)),
                        ("승패 소리 멈춤(Pause)", () => bgm.Pause()),
                        ("승패 소리 1초", () => { }),
                        ("이음(Resume)", () => bgm.Resume()),
                        ("끝", () => { }),
                    };
                    int at = 0;
                    Sound("앞");
                    var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                    timer.Tick += (_, _) =>
                    {
                        var (name, act) = steps[at];
                        act();
                        Sound(name);
                        if (++at == steps.Length) timer.Stop();
                    };
                    timer.Start();
                }, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=mybugs — 버그 리포트의 「내 리포트」 창을 띄운다(받는 곳은 CDS_STATS_URL).
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") == "mybugs")
                window.Dispatcher.BeginInvoke(() =>
                {
                    Log("내 리포트 창을 띄운다");
                    // 창은 주인 가운데(CenterOwner)가 아니라 실제 화면 가운데에 선다 — 주인이 -8000 이라 스냅숏 밖이다. 뜬 뒤 주인 안으로 옮긴다.
                    window.Dispatcher.BeginInvoke(() =>
                    {
                        foreach (Window w in window.OwnedWindows)
                            if (w is MyBugReportsDialog) { w.Left = window.Left + 80; w.Top = window.Top + 80; }
                    }, DispatcherPriority.ApplicationIdle);
                    MyBugReportsDialog.Open(window);
                }, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=livemap — 도시락 「세계지도」 창을 띄운다(모달이 아니다 — CDS_SAIL 과 함께 쓰면 배를 따라가는지 본다).
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") == "livemap")
                window.Dispatcher.BeginInvoke(() =>
                {
                    Log("세계지도 창을 띄운다");
                    GameSettings.ShowLiveMapMenu = true;   // 뱃길은 이 모드가 켜져 있어야 적힌다
                    if (Environment.GetEnvironmentVariable("CDS_MAPCITY") != null) window.LoadSaveForTest();
                    window.OpenLiveMapForTest();
                    foreach (Window w in window.OwnedWindows)
                        if (w is LiveMapWindow) { w.Left = window.Left + 60; w.Top = window.Top + 60; }
                    // CDS_MAPCITY=<도시> — 그 도시 둘레를 키워 보인다.
                    if (int.TryParse(Environment.GetEnvironmentVariable("CDS_MAPCITY"), out int mapCity) && GameMapCoords.TryCityCell(mapCity, out double cityX, out double cityY))
                        window.Dispatcher.BeginInvoke(() =>
                        {
                            foreach (Window w in window.OwnedWindows)
                                if (w is LiveMapWindow map) map.ShowCellForTest(cityX, cityY);
                        }, DispatcherPriority.ApplicationIdle);
                    // CDS_MAPREGION=<번호> — 그 해역 탭을 누른 것처럼(창이 다 그려진 뒤).
                    if (int.TryParse(Environment.GetEnvironmentVariable("CDS_MAPREGION"), out int region))
                        window.Dispatcher.BeginInvoke(() =>
                        {
                            foreach (Window w in window.OwnedWindows)
                                if (w is LiveMapWindow map) map.ShowRegionForTest(region);
                        }, DispatcherPriority.ApplicationIdle);
                }, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=cityprice:<도시 번호> — 매입 정보 「시세」에서 그 도시를 누른 창 · citypick — 그 도시 고르기 지도.
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") is { } priceDialog && (priceDialog is "citypick" or "cargo" || priceDialog.StartsWith("cityprice:") || priceDialog.StartsWith("citysold:") || priceDialog.StartsWith("citybuyers:")))
                window.Dispatcher.BeginInvoke(() =>
                {
                    window.Dispatcher.BeginInvoke(() =>
                    {
                        foreach (Window w in window.OwnedWindows)
                            if (w is CityPriceDialog or LiveMapWindow or CargoRankDialog) { w.Left = window.Left + 60; w.Top = window.Top + 40; }
                    }, DispatcherPriority.ApplicationIdle);
                    if (priceDialog == "citypick") window.CityPickForTest();
                    else if (priceDialog == "cargo") window.CargoForTest();
                    else if (priceDialog.StartsWith("citysold:") && int.TryParse(priceDialog[9..], out int soldCity)) window.CityPriceForTest(soldCity, sold: true);
                    // citybuyers:<도시>:<교역품> — 교역소에서 교역품을 눌러 「비싸게 팔리는 도시」
                    else if (priceDialog.StartsWith("citybuyers:") && priceDialog[11..].Split(':') is [var bc, var bk] && int.TryParse(bc, out int buyCity) && int.TryParse(bk, out int buyKind))
                        window.CityPriceForTest(buyCity, buyersOf: buyKind);
                    else if (priceDialog[10..].Split(':') is [var cityText, var kindText] && int.TryParse(cityText, out int srcCity) && int.TryParse(kindText, out int srcKind))
                        window.CityPriceForTest(srcCity, sourcesOf: srcKind);   // cityprice:<도시>:<교역품> — 그 교역품을 파는 도시
                    else if (int.TryParse(priceDialog[10..], out int city)) window.CityPriceForTest(city);
                }, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=patroninfo:<이름> — 후원자 정보 창 하나(정보 등급은 시험 폴더 game-settings.json 의 InfoLevel).
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") is { } infoDialog && infoDialog.StartsWith("patroninfo:"))
                window.Dispatcher.BeginInvoke(() =>
                {
                    window.Dispatcher.BeginInvoke(() =>
                    {
                        if (window.OwnedWindows.OfType<PatronInfoDialog>().FirstOrDefault() is not { } shown) { Log("후원자 정보 창이 안 떴다"); return; }
                        shown.Left = window.Left + 60;
                        shown.Top = window.Top + 40;
                        SavePng(shown, Path.Combine(OffscreenTest.OutputFolder, "patroninfo.png"));
                    }, DispatcherPriority.ApplicationIdle);
                    window.PatronInfoForTest(infoDialog["patroninfo:".Length..]);
                }, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=hints:<번호>[,<번호>…] — 그 힌트들을 쥔 취득 힌트 일람(향상된 힌트 보기) — 후원자 얼굴 줄을 본다.
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") is { } hintDialog && hintDialog.StartsWith("hints:"))
                window.Dispatcher.BeginInvoke(() =>
                {
                    window.Dispatcher.BeginInvoke(() =>
                    {
                        foreach (Window w in window.OwnedWindows)
                            if (w is HintBrowserDialog) { w.Left = window.Left + 60; w.Top = window.Top + 60; }
                    }, DispatcherPriority.ApplicationIdle);
                    var pinTip = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
                    pinTip.Tick += (_, _) => { pinTip.Stop(); Application.Current.Windows.OfType<HintBrowserDialog>().FirstOrDefault()?.PinTipForTest(); };
                    pinTip.Start();
                    window.HintsForTest([.. hintDialog["hints:".Length..].Split(',').Select(int.Parse)]);
                }, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=loadlist — 시험 세이브 폴더의 세이브들로 게임 로드 목록을 띄운다.
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") == "loadlist")
                window.Dispatcher.BeginInvoke(window.LoadListForTest, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=questsave — 시험 세이브 폴더의 SAVEDATA.CDS 를 이어서 계약 진행 창을 띄운다.
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") is "questsave" or "questhint")
                window.Dispatcher.BeginInvoke(window.QuestFromSaveForTest, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=fleetsave — 시험 폴더의 세이브를 이어서 함대정보를 띄운다.
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") == "fleetsave")
                window.Dispatcher.BeginInvoke(window.FleetFromSaveForTest, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=cityinfo — 시험 세이브의 도시에서 항구 마을정보를 두 곳 듣는다.
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") == "cityinfo")
                window.Dispatcher.BeginInvoke(window.CityInfoForTest, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=overlays:<도시> — 부하 · 힌트 · 계약을 갖춘 채 도시에 든다(오버레이 쪽지 그림용).
            if (Environment.GetEnvironmentVariable("CDS_DIALOG")?.Split(':') is ["overlays", var overlayCity, .. var overlayMore])
            {
                window.Dispatcher.BeginInvoke(() => Log("오버레이 — 저장했다 읽은 이야기 " + window.OverlaysForTest(int.Parse(overlayCity))), DispatcherPriority.ApplicationIdle);
                // 뒤에 :quest 를 붙이면 Q 를 세 번 누른 것처럼 — 열고, 닫고, 다시 연다(계약 진행 창).
                int pressed = 0;
                var questKey = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };
                questKey.Tick += (_, _) =>
                {
                    // 입항 알림이 떠 있으면 단추가 쉰다 — 먼저 닫는다.
                    foreach (var note in Application.Current.Windows.OfType<ConfirmDialog>().ToList()) note.Close();
                    if (++pressed < 3) return;
                    if (pressed == 5) questKey.Stop();
                    var all = Application.Current.Windows.OfType<Window>().Where(w => w.IsVisible).ToList();
                    var at = all.OfType<QuestHelperDialog>().FirstOrDefault() ?? (Window?)all.OfType<CityPicView>().FirstOrDefault() ?? window;
                    window.Dispatcher.BeginInvoke(() =>
                    {
                        var open = Application.Current.Windows.OfType<QuestHelperDialog>().Where(w => w.IsVisible).ToList();
                        // 화면 밖이면 가운데 놓기가 빗나가 사람 화면에 뜬다 — 게임 창 안에 놓는다.
                        foreach (var w in open) (w.Left, w.Top) = (window.Left + 360, window.Top + 200);
                        Log($"Q 뒤 — 퀘스트 창 {open.Count} · 뜬 창 {string.Join(", ", Application.Current.Windows.OfType<Window>().Where(w => w.IsVisible).Select(w => $"{w.GetType().Name}({w.Left:0},{w.Top:0})"))}");
                    }, DispatcherPriority.ApplicationIdle);
                    // 창이 닫힐 때까지 안 돌아오니 시계 밖에서 누른다 — 안에서 누르면 다음 눈금이 안 온다.
                    window.Dispatcher.BeginInvoke(() =>
                    {
                        if (overlayMore is not ["questbutton"]) { Press(at, System.Windows.Input.Key.Q); return; }
                        if (all.OfType<QuestButton>().FirstOrDefault()?.Content is UIElement face)
                            face.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left)
                                { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
                        else Log("계약 단추가 없다");
                    }, DispatcherPriority.Input);
                };
                if (overlayMore is ["quest"] or ["questbutton"]) questKey.Start();
            }
            // CDS_DIALOG=townwalk:<도시>:<목적지> — 함대 없는 도시에서 세계지도 자동이동을 고른다.
            if (Environment.GetEnvironmentVariable("CDS_DIALOG")?.Split(':') is ["townwalk", var walkFrom, var walkTo])
                window.Dispatcher.BeginInvoke(() =>
                {
                    ShootAndEnter(window);
                    window.TownWalkForTest(int.Parse(walkFrom), int.Parse(walkTo), Log);
                }, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=mates — 부하편성 창.
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") == "mates")
                window.Dispatcher.BeginInvoke(() =>
                {
                    ShootAndEnter(window);
                    // 여자 하나 · 남자 둘을 앉히고 넷째 자리는 비워 둔다.
                    var people = window.CurrentGame.World?.People ?? [];
                    int slot = 0;
                    foreach (var row in people.Where(r => r.Female && r.Name.Length > 0).Take(1).Concat(people.Where(r => !r.Female && r.Name.Length > 0).Skip(5).Take(2)))
                        window.CurrentGame.Player.SetMate(slot++, row.Name, row.Id);
                    MateRosterDialog.Show(window, window.CurrentGame.Player, window.CurrentGame.World?.People, window.CurrentGame);
                }, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=gift:<개수> — 술집 「선물을 보낸다」의 고르기 창을 선물감 그만큼으로 띄운다. CDS_GIFTPRESS=<줄> 이면 그 줄의 그림을 누른다.
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") is { } giftDialog && giftDialog.StartsWith("gift:"))
                window.Dispatcher.BeginInvoke(() =>
                {
                    var game = window.CurrentGame;
                    var gifts = Enumerable.Range(0, 400).Where(id => game.Items?.Find(id) is { Category: Engine.Town.Barmaids.GiftCategory })
                                          .Take(int.Parse(giftDialog[5..])).ToList();
                    window.Dispatcher.BeginInvoke(() =>
                    {
                        if (window.OwnedWindows.OfType<ChoiceDialog>().FirstOrDefault() is not { } pick) return;
                        (pick.Left, pick.Top) = (window.Left + 40, window.Top + 40);
                        var pictures = Pictures(pick).ToList();
                        Log($"선물 {gifts.Count}개 · 그림 {pictures.Count}개 · 창 {pick.ActualWidth:0}x{pick.ActualHeight:0}");
                        if (!int.TryParse(Environment.GetEnvironmentVariable("CDS_GIFTPRESS"), out int row)) return;
                        var down = new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent };
                        pictures[row].RaiseEvent(down);
                        Log($"누름을 삼켰나 {down.Handled}");
                        pictures[row].RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
                    }, DispatcherPriority.ApplicationIdle);
                    Log($"고른 줄 {TavernMenu.PickGift(window, game, gifts, [.. gifts.Select(id => game.Items!.Find(id)!.Value.Name)])}");

                    static IEnumerable<System.Windows.Controls.Image> Pictures(DependencyObject at)
                    {
                        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(at); i++)
                        {
                            var child = System.Windows.Media.VisualTreeHelper.GetChild(at, i);
                            if (child is System.Windows.Controls.Image { Source: System.Windows.Media.Imaging.BitmapSource { PixelWidth: 120 } } image) yield return image;
                            foreach (var deep in Pictures(child)) yield return deep;
                        }
                    }
                }, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=buried — 물음창(과 그 위의 물음창)을 지도 뒤로 보냈다가 도로 올라오는지 앞뒤 순서를 적는다(버그 리포트 #167).
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") == "buried")
                window.Dispatcher.BeginInvoke(() =>
                {
                    window.Dispatcher.BeginInvoke(() =>
                    {
                        var first = window.OwnedWindows.OfType<ConfirmDialog>().First(w => w.IsVisible);
                        Log($"뜬 뒤 {GameWindow.OrderNote()}");
                        first.BuryForTest();
                        Log($"묻은 뒤 {GameWindow.OrderNote()}");
                        Log($"올린 수 {GameWindow.RaiseOver(window)} — {GameWindow.OrderNote()}");
                        window.Dispatcher.BeginInvoke(() =>
                        {
                            var second = first.OwnedWindows.OfType<ConfirmDialog>().First(w => w.IsVisible);
                            second.BuryForTest();
                            first.BuryForTest();
                            Log($"둘 다 묻은 뒤 {GameWindow.OrderNote()}");
                            Log($"올린 수 {GameWindow.RaiseOver(window)} — {GameWindow.OrderNote()}");
                            second.Close();
                            Log($"위 창을 닫는 중 올린 수 {GameWindow.RaiseOver(first)}");
                            window.Dispatcher.BeginInvoke(() => { first.Close(); Log("아래 창도 닫음"); }, DispatcherPriority.ApplicationIdle);
                        }, DispatcherPriority.ApplicationIdle);
                        ConfirmDialog.Ask(first, "두 번째 물음");
                        Log("두 번째 물음이 돌아왔다");
                    }, DispatcherPriority.ApplicationIdle);
                    ConfirmDialog.Ask(window, "첫 번째 물음");
                    Log($"첫 번째 물음이 돌아왔다 · 남은 창 {GameWindow.OrderNote()} · 올릴 것 {GameWindow.RaiseOver(window)}");
                }, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=minimized — 최소화한 채 물음을 내면 도로 펼 때까지 안 뜨는지 적는다(버그 리포트 #168).
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") == "minimized")
                window.Dispatcher.BeginInvoke(() =>
                {
                    int Shown() => window.OwnedWindows.OfType<ConfirmDialog>().Count(w => w.IsVisible);
                    void After(double secs, Action act)
                    {
                        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(secs) };
                        t.Tick += (_, _) => { t.Stop(); act(); };
                        t.Start();
                    }
                    window.WindowState = WindowState.Minimized;
                    After(2, () => { Log($"최소화한 동안 뜬 물음 {Shown()}"); window.WindowState = WindowState.Normal; });
                    After(3, () =>
                    {
                        Log($"도로 편 뒤 뜬 물음 {Shown()} · {GameWindow.OrderNote()}");
                        window.OwnedWindows.OfType<ConfirmDialog>().FirstOrDefault(w => w.IsVisible)?.Close();
                    });
                    ConfirmDialog.Ask(window, "최소화 물음");
                    Log("최소화 물음이 돌아왔다");
                }, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=tips — 글만 단 말풍선이 커서에서 떨어지는 값을 적는다. 띄우면 사람 화면의 커서 곁에 뜨므로 재기만 한다.
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") == "tips")
                window.Dispatcher.BeginInvoke(() =>
                {
                    var tip = new System.Windows.Controls.ToolTip { Content = "경로 지우기" };
                    tip.Measure(new Size(400, 200));
                    var own = new System.Windows.Controls.ToolTip { Content = "제 자리", HorizontalOffset = 5 };
                    own.Measure(new Size(400, 200));
                    Log($"말풍선 띄움 {tip.HorizontalOffset},{tip.VerticalOffset} · 크기 {tip.DesiredSize.Width:0}x{tip.DesiredSize.Height:0} · 따로 정한 것 {own.HorizontalOffset},{own.VerticalOffset} · 자리 {tip.Placement}");
                }, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=bookmark:<도시>[:read|:off] — 도서관 「읽을 책」 표시. 도시 -1 이면 시험 세이브를 잇는다.
            if (Environment.GetEnvironmentVariable("CDS_DIALOG")?.Split(':') is ["bookmark", var markCity, .. var markMore])
                window.Dispatcher.BeginInvoke(() => window.BookMarkForTest(int.Parse(markCity), markMore is [var more] ? more : ""), DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=noble — 작위 혜택 창.
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") == "noble")
                window.Dispatcher.BeginInvoke(() =>
                {
                    ShootAndEnter(window);
                    PersonInfoDialog.ShowNobility(window, window.CurrentGame);
                }, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=tavern:<도시>:<힌트> — 그 힌트로 계약한 채 그 도시 술집에서 「정보를 듣는다」를 누른다. 뜨는 창마다 찍고 Enter 로 넘긴다.
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") is { } tavernDialog && tavernDialog.StartsWith("tavern:"))
                window.Dispatcher.BeginInvoke(() =>
                {
                    int[] at = [.. tavernDialog["tavern:".Length..].Split(':').Select(int.Parse)];
                    ShootAndEnter(window);
                    window.HearInfoForTest(at[0], at[1]);
                    Log("술집 정보 듣기가 끝났다");
                }, DispatcherPriority.ApplicationIdle);
            // CDS_ZOOM=<걸음> — 지도 휠을 그만큼 굴린 것처럼 키우고(+) 줄인다(-). 넓은 바다를 한 장에 담을 때.
            if (int.TryParse(Environment.GetEnvironmentVariable("CDS_ZOOM"), out int zoomSteps))
                window.Dispatcher.BeginInvoke(() =>
                {
                    for (int i = 0; i < Math.Abs(zoomSteps); i++)
                        window.MapHost.Zoom(Math.Sign(zoomSteps), new Point(window.ActualWidth / 2, window.ActualHeight / 2));
                }, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=nav — 네비게이션 창(목적지 도시 고르기)을 띄운다. 육지면 세계지도 창이 뜬다.
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") == "nav")
                window.Dispatcher.BeginInvoke(() =>
                {
                    Log("네비게이션 창을 띄운다");
                    // 딸린 창은 창 안에 들어와야 스냅샷에 찍힌다 — 뜬 뒤에 자리를 옮긴다.
                    window.Dispatcher.BeginInvoke(() =>
                    {
                        foreach (Window w in window.OwnedWindows)
                            if (w is AutoSailDialog or LiveMapWindow) { w.Left = window.Left + 60; w.Top = window.Top + 60; }
                    }, DispatcherPriority.ApplicationIdle);
                    window.NavByKey();
                    Log("네비게이션 창이 닫혔다");
                }, DispatcherPriority.ApplicationIdle);
            // CDS_HOSTILE=all — 항구를 가진 모든 나라를 적대(출입여부 2)로 둔다. CDS_PIRATE=1 이면 이어서 해적 공화국에 가담한다(Piracy).
            if (Environment.GetEnvironmentVariable("CDS_HOSTILE") == "all")
                window.Dispatcher.BeginInvoke(() => Log(window.HostileAllForTest()), DispatcherPriority.ApplicationIdle);
            // CDS_NOBLE=<국적>:<작위>:<도시> — 작위 대본이 그 도시 술집 · 왕궁에서 열리는지 적는다.
            if (Environment.GetEnvironmentVariable("CDS_NOBLE") is { } noble && noble.Split(':') is [var nn, var nr, var nc]
                && int.TryParse(nn, out int nobleNation) && int.TryParse(nr, out int nobleRank) && int.TryParse(nc, out int nobleCity))
                window.Dispatcher.BeginInvoke(() => Log(window.NobleProbeForTest(nobleNation, nobleRank, nobleCity)), DispatcherPriority.ApplicationIdle);
            if (Environment.GetEnvironmentVariable("CDS_PIRATE") == "1")
                window.Dispatcher.BeginInvoke(() => Log(window.JoinPiratesForTest()), DispatcherPriority.ApplicationIdle);
            // CDS_FOUND=<이름>[,<이름>…] — 그 이름의 발견물들을 찾은 것으로 적는다(사람 발견물 그림이 지도에 서는지 본다).
            if (Environment.GetEnvironmentVariable("CDS_FOUND") is { Length: > 0 } found)
                window.Dispatcher.BeginInvoke(() =>
                    Log("찾은 것으로 적었다 — " + string.Join(", ", window.DiscoverForTest(found.Split(',')))),
                    DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=areapick[:x1,y1,x2,y2[,land]] — 사람 발견물 창의 「지도에서 고르기…」 창(세계지도 고르기 모드)을 띄운다.
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") is { } pickDialog && (pickDialog == "areapick" || pickDialog.StartsWith("areapick:")))
                window.Dispatcher.BeginInvoke(() =>
                {
                    var n = pickDialog.Length > 9 ? pickDialog[9..].Split(',').Select(t => int.TryParse(t, out int v) ? v : -1).ToArray() : [];
                    DiscoveryAreaPicker.Area? start = n.Length >= 4 ? new(n[0], n[1], n[2], n[3], n.Length > 4 && n[4] == 1) : null;
                    Log($"자리 고르기 창을 띄운다 — 처음 범위 {start?.ToString() ?? "(없음)"}");
                    window.Dispatcher.BeginInvoke(() =>
                    {
                        foreach (Window w in window.OwnedWindows)
                            if (w is LiveMapWindow) { w.Left = window.Left + 20; w.Top = window.Top + 20; }
                    }, DispatcherPriority.ApplicationIdle);
                    var got = window.PickAreaForTest(start);
                    Log($"자리 고르기 창이 닫혔다 — {got?.ToString() ?? "(그만둠)"}");
                }, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=mod[:찾는 말] — 모드 창을 띄우고 찾기 칸에 그 말을 넣는다. 창은 주인 안으로 옮겨 스냅숏에 들게 한다.
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") is { } modDialog && (modDialog == "mod" || modDialog.StartsWith("mod:")))
                window.Dispatcher.BeginInvoke(() =>
                {
                    // mod:tab:<탭>[:<항목>] 이면 찾는 대신 그 탭을 펴고 그 줄의 설명을 낸다.
                    string[]? tab = modDialog.StartsWith("mod:tab:") ? modDialog["mod:tab:".Length..].Split(':') : null;
                    string? query = tab == null && modDialog.Length > 4 ? modDialog[4..] : null;
                    Log($"모드 창을 띄운다 — 찾는 말 {query ?? "(없음)"}");
                    window.Dispatcher.BeginInvoke(() =>
                    {
                        foreach (Window w in window.OwnedWindows)
                            if (w is ModDialog mod)
                            {
                                w.Left = window.Left + 20;
                                w.Top = window.Top + 20;
                                if (tab != null) mod.ShowTabForTest(tab[0], tab.Length > 1 ? tab[1] : null);
                            }
                    }, DispatcherPriority.ApplicationIdle);
                    window.OpenModForTest(query);
                    Log("모드 창이 닫혔다");
                }, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=acc[:del:<자리>][,hide:<자리>] — 누적 캐릭터를 등장시킨 게임으로 두고 누적 캐릭터 창을 띄운다. del 이면 그 자리(0~4)
            // 사람을 묻지 않고 지운 뒤 json · 인물 276~280 · 행적 대본을 적고, 세상을 새로 지어(불러오기와 같은 길) 되살아나지 않는지 본다.
            // hide 면 그 자리 사람의 「등장 안 함」을 켠다(json 깃발만 — 지금 게임은 그대로).
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") is { } accDialog && (accDialog == "acc" || accDialog.StartsWith("acc:")))
                window.Dispatcher.BeginInvoke(() =>
                {
                    string Names() => string.Join(", ", Engine.AccData.Load().Select(c => $"{c.Name}[{c.Id}]{(c.Hidden ? "(숨김)" : "")}"));
                    Log($"누적 캐릭터 파일 {Engine.AccData.Path} — {Names()}");
                    Log("앉힘 " + window.CumulativeStateForTest(open: true));
                    var ops = accDialog.Length > 4 ? accDialog[4..].Split(',') : [];
                    int Slot(string op) => ops.Select(o => o.Split(':')).Where(p => p.Length == 2 && p[0] == op)
                                              .Select(p => int.TryParse(p[1], out int n) ? n : -1).DefaultIfEmpty(-1).First();
                    int slot = Slot("del"), hideSlot = Slot("hide");
                    window.OpenCumulativeForTest(dialog =>
                    {
                        // 주인이 -8000 이라 CenterOwner 가 실제 화면 가운데에 세운다 — 자리를 다 잡은 뒤 주인 안으로 옮겨 스냅숏에 들게 한다.
                        window.Dispatcher.BeginInvoke(() => { dialog.Left = window.Left + 40; dialog.Top = window.Top + 20; },
                                                      DispatcherPriority.ApplicationIdle);
                        var seats = window.CurrentGame.Player.AccSeats;
                        string? SeatId(int at) => seats != null && at >= 0 && at < seats.Count ? seats[at] : null;
                        if (SeatId(hideSlot) is { } hideId)
                        {
                            dialog.SetHidden(hideId, true);
                            Log($"자리 {hideSlot} 등장 안 함 [{hideId}] — 파일 {Names()} · 새 게임 자리 {string.Join(",", Engine.AccData.SeatsForNewGame())}");
                        }
                        if (slot < 0) return;
                        string? id = SeatId(slot);
                        Log($"자리 {slot} 지우기 [{id}] — {(id != null && dialog.Delete(id, ask: false) ? "지웠다" : "못 지웠다")}");
                        Log($"지운 뒤 파일 — {Names()}");
                        Log("지운 뒤 " + window.CumulativeStateForTest(open: false));
                        window.RebuildWorldForTest();
                        Log("다시 지은 뒤 " + window.CumulativeStateForTest(open: false));
                    });
                    Log("누적 캐릭터 창이 닫혔다");
                }, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=dev:<탭> — 개발 창을 그 탭(「에디터」 따위)으로 띄운다. 창은 주인 안으로 옮겨 스냅숏에 들게 한다.
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") is { } devDialog && devDialog.StartsWith("dev:"))
                window.Dispatcher.BeginInvoke(() =>
                {
                    Log($"개발 창을 띄운다 — 탭 {devDialog[4..]}");
                    window.LoadSaveForTest();
                    window.Dispatcher.BeginInvoke(() =>
                    {
                        foreach (Window w in window.OwnedWindows)
                            if (w is DevDialog) { w.Left = window.Left + 40; w.Top = window.Top + 20; }
                        // CDS_DEVSPOUSE=1 — 아내 고르기 단추를 누르고 목록을 옆에 놓는다. 2 면 고른 줄을 결정까지 한다.
                        if (Environment.GetEnvironmentVariable("CDS_DEVSPOUSE") is not { } spouse
                            || window.OwnedWindows.OfType<DevDialog>().FirstOrDefault()?.SpouseButtonForTest is not { } button) return;
                        window.Dispatcher.BeginInvoke(() =>
                        {
                            if (Application.Current.Windows.OfType<ListPickDialog>().FirstOrDefault() is not { } list) { Log("여급 목록이 안 떴다"); return; }
                            (list.Left, list.Top) = (window.Left + 640, window.Top + 180);
                            Log("여급 목록이 떴다");
                            if (spouse == "2") { Press(list, System.Windows.Input.Key.Down); Press(list, System.Windows.Input.Key.Enter); Log($"아내 → {window.CurrentGame.Player.Spouse} {window.CurrentGame.Player.SpouseId}"); }
                        }, DispatcherPriority.ApplicationIdle);
                        button.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left)
                            { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
                    }, DispatcherPriority.ApplicationIdle);
                    var opening = System.Diagnostics.Stopwatch.StartNew();
                    window.Dispatcher.BeginInvoke(() =>
                    {
                        Log($"개발 창이 뜨기까지 {opening.ElapsedMilliseconds}ms");
                        if (Environment.GetEnvironmentVariable("CDS_DEVTABS") == "1" && window.OwnedWindows.OfType<DevDialog>().FirstOrDefault() is { } dev)
                            foreach (string line in dev.PressTabsForTest().ToList()) Log("탭 " + line);
                        // CDS_DEVPAGE=다음,다음,=글,전체 — 쪽 넘기기 · 찾기를 차례로 해 본다.
                        if (Environment.GetEnvironmentVariable("CDS_DEVPAGE") is { Length: > 0 } turns && window.OwnedWindows.OfType<DevDialog>().FirstOrDefault() is { } paged)
                            foreach (string turn in turns.Split(',')) Log("쪽 " + paged.PageForTest(turn));
                    }, DispatcherPriority.ApplicationIdle);
                    window.OpenDevForTest(devDialog[4..]);
                    Log("개발 창이 닫혔다");
                }, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=userdiscovery[:<탭>] — 커스텀 발견물 창을 그 탭으로 띄운다. CDS_ITEMPIC=<그림> 이면 고른 아이템의 그림 칸에 올린다(끌기 전 첫 자리).
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") is { } userDialog && (userDialog == "userdiscovery" || userDialog.StartsWith("userdiscovery:")))
                window.Dispatcher.BeginInvoke(() =>
                {
                    string? tab = userDialog.Length > 14 ? userDialog[14..] : null;
                    Log($"커스텀 발견물 창을 띄운다 — 탭 {tab ?? "(발견물)"}");
                    window.Dispatcher.BeginInvoke(() =>
                    {
                        foreach (Window w in window.OwnedWindows)
                            if (w is UserDiscoveryDialog found)
                            {
                                (w.Left, w.Top) = (window.Left + 10, window.Top + 10);
                                if (Environment.GetEnvironmentVariable("CDS_ITEMPIC") is { Length: > 0 } picture)
                                    Log($"아이템 그림 올리기 — {found.LoadItemPicture(picture)}");
                                // CDS_LINEUP=줄[,복제] — 「함대」 탭의 편성 줄을 고르고, 복제까지 해 본다.
                                if (Environment.GetEnvironmentVariable("CDS_LINEUP") is { Length: > 0 } lineup && found.FleetsForTest is { } fleets)
                                    Log("편성 " + fleets.LineupForTest(int.Parse(lineup.Split(',')[0]), lineup.EndsWith(",복제")));
                                // CDS_SHIPTEST=1 — 「선박」 탭에서 복제 · 고침 · 저장 · 함대에 넣기 · 지우기를 해 본다.
                                if (Environment.GetEnvironmentVariable("CDS_SHIPTEST") == "1" && found.ShipsForTest is { } ships)
                                    Log("선박 " + ships.RunForTest());
                                // CDS_USERSORT=0,1,2,3 — 목록 차례를 차례로 바꿔 본다.
                                if (Environment.GetEnvironmentVariable("CDS_USERSORT") is { Length: > 0 } orders)
                                    foreach (string order in orders.Split(',')) Log("정렬 " + found.SortForTest(int.Parse(order)));
                            }
                    }, DispatcherPriority.ApplicationIdle);
                    window.OpenUserDiscoveriesForTest(tab);
                    Log("커스텀 발견물 창이 닫혔다");
                }, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=fleet[:<함대>] · seapick[:<해전 줄>] — 함대 창 · 해전 넣기 창을 띄운다.
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") is { } fleetDialog && (fleetDialog.StartsWith("fleet") || fleetDialog.StartsWith("seapick")))
                window.Dispatcher.BeginInvoke(() =>
                {
                    window.Dispatcher.BeginInvoke(() =>
                    {
                        foreach (Window w in window.OwnedWindows)
                        {
                            if (w is FleetDialog or SeaBattlePickerDialog) (w.Left, w.Top) = (window.Left + 10, window.Top + 10);
                            // fleet:만들기 — 고르는 창. CDS_FLEETWAY=<단추 글> 이면 그 단추를 누르고 뜬 함대 창을 본다.
                            if (w is FleetStartDialog ask)
                            {
                                (w.Left, w.Top) = (window.Left + 10, window.Top + 10);
                                if (Environment.GetEnvironmentVariable("CDS_FLEETWAY") is { Length: > 0 } way)
                                {
                                    window.Dispatcher.BeginInvoke(() =>
                                    {
                                        foreach (Window made in window.OwnedWindows)
                                            if (made is FleetDialog) (made.Left, made.Top) = (window.Left + 10, window.Top + 10);
                                    }, DispatcherPriority.ApplicationIdle);
                                    ask.PressForTest(way);
                                }
                                break;
                            }
                            // CDS_PICKJOB=<직업> — 제독 표를 그 직업으로 거르고 무력 머리글을 한 번(CDS_PICKSORT 번) 누른다.
                            if (w is SeaBattlePickerDialog pick && Environment.GetEnvironmentVariable("CDS_PICKJOB") is { Length: > 0 } job)
                                Log("제독 표 — " + pick.SortForTest(job, int.TryParse(Environment.GetEnvironmentVariable("CDS_PICKSORT"), out int n) ? n : 1));
                        }
                    }, DispatcherPriority.ApplicationIdle);
                    Log($"함대 창이 닫혔다 — {(fleetDialog.StartsWith("fleet") ? window.OpenFleetForTest(null, fleetDialog.Length > 6 ? fleetDialog[6..] : null) : window.OpenFleetForTest(fleetDialog.Length > 8 ? fleetDialog[8..] : ""))}");
                }, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=seascene:<해전 줄> — 발견물 장면의 「[해전]」 줄로 실제 해전 판을 연다.
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") is { } seaScene && seaScene.StartsWith("seascene:"))
                window.Dispatcher.BeginInvoke(() =>
                {
                    window.Dispatcher.BeginInvoke(() =>
                    {
                        foreach (Window w in window.OwnedWindows)
                            if (w is SeaCombatDialog) { (w.Left, w.Top) = (window.Left + 10, window.Top + 10); Log($"해전 판이 떴다 {w.ActualWidth:0}x{w.ActualHeight:0}"); }
                    }, DispatcherPriority.ApplicationIdle);
                    Log($"해전 판이 닫혔다 — {window.SeaSceneForTest(seaScene[9..], Log)}");
                }, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=duelpick[:<일기토 줄>] — 일기토 넣기 창을 띄운다.
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") is { } duelPick && duelPick.StartsWith("duelpick"))
                window.Dispatcher.BeginInvoke(() =>
                {
                    window.Dispatcher.BeginInvoke(() =>
                    {
                        foreach (Window w in window.OwnedWindows)
                            if (w is DuelPickerDialog) (w.Left, w.Top) = (window.Left + 10, window.Top + 10);
                    }, DispatcherPriority.ApplicationIdle);
                    Log($"일기토 넣기 창이 닫혔다 — {window.OpenDuelPickerForTest(duelPick.Length > 9 ? duelPick[9..] : "")}");
                }, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=shareddiscovery — 도시락 「추가 발견물」을 누르면 먼저 뜨는 공유 발견물 창을 띄운다(목록은 CDS_STATS_URL 에서 받는다).
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") == "shareddiscovery")
                window.Dispatcher.BeginInvoke(() =>
                {
                    Log("공유 발견물 창을 띄운다");
                    window.Dispatcher.BeginInvoke(() =>
                    {
                        foreach (Window w in window.OwnedWindows)
                            if (w is SharedDiscoveryDialog) (w.Left, w.Top) = (window.Left + 10, window.Top + 10);
                    }, DispatcherPriority.ApplicationIdle);
                    window.OpenSharedDiscoveriesForTest();
                    Log("공유 발견물 창이 닫혔다");
                }, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=childname — 자녀 이름 다시 짓기 창(선명입력 창)을 띄우고, 뜬 뒤 그 창의 초점이 어디 갔는지 적은 다음 닫는다.
            // 화면 밖 창은 활성이 안 되므로 글쇠 초점(Keyboard)이 아니라 창이 쥔 논리 초점(FocusManager)을 본다.
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") == "childname")
                window.Dispatcher.BeginInvoke(() =>
                {
                    Log("자녀 이름 창을 띄운다");
                    window.Dispatcher.BeginInvoke(() =>
                    {
                        foreach (Window w in window.OwnedWindows)
                            if (w is ShipNameDialog)
                            {
                                var held = System.Windows.Input.FocusManager.GetFocusedElement(w);
                                string text = held is System.Windows.Controls.TextBox box ? $" 「{box.Text}」 고른 {box.SelectionLength}자" : "";
                                Log($"자녀 이름 창 초점 — {held?.GetType().Name ?? "(없음)"}{text}");
                                w.Close();
                            }
                    }, DispatcherPriority.ApplicationIdle);
                    var got = ShipNameDialog.Ask(window, "후안", ["후안", "카를로스"], "아들의 이름", 8);
                    Log($"자녀 이름 창이 닫혔다 — {got ?? "(중단)"}");
                }, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=trade:<도시> — 그 도시 교역소 매매 창을 짐을 실은 채 띄운다. CDS_START 로 그 도시 앞바다에 든 뒤에 쓴다.
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") is { } dialog && dialog.StartsWith("trade:")
                && int.TryParse(dialog[6..], out int tradeCity))
                window.Dispatcher.BeginInvoke(() =>
                {
                    Log($"매매 창을 띄운다 — 도시 {tradeCity}");
                    window.Dispatcher.BeginInvoke(() =>
                    {
                        foreach (Window w in window.OwnedWindows)
                            if (w is TradePostDialog) { w.Left = window.Left + 40; w.Top = window.Top + 40; }
                    }, DispatcherPriority.ApplicationIdle);
                    string error = window.OpenTradeForTest(tradeCity);
                    if (error.Length > 0) Log($"매매 창 실패 — {error}");
                }, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=library:<도시>[:menu[:<글쇠>]] — 그 도시 도서관 서가를 띄운다. menu 면 오른쪽 단추를 눌러
            // 「서적 선택」 차림표를 내고, 글쇠를 주면 차림표에 그 글쇠를 한 번 보낸다(Up 이면 맨 끝 줄로 감겨 굴러간다).
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") is { } lib && lib.StartsWith("library:")
                && lib.Split(':') is { Length: >= 2 } libParts && int.TryParse(libParts[1], out int libCity))
                window.Dispatcher.BeginInvoke(() =>
                {
                    Log($"도서관 서가를 띄운다 — 도시 {libCity}");
                    window.Dispatcher.BeginInvoke(() =>
                    {
                        foreach (Window w in window.OwnedWindows)
                        {
                            if (w is not LibraryDialog shelf) continue;
                            shelf.Left = window.Left + 40;
                            shelf.Top = window.Top + 40;
                            if (libParts.Length < 3 || libParts[2] != "menu") continue;
                            window.Dispatcher.BeginInvoke(() =>
                            {
                                foreach (Window c in shelf.OwnedWindows)
                                {
                                    c.Left = shelf.Left + 120;      // 화면 밖이면 가운데 놓기가 (0, 0) 으로 빗나간다
                                    c.Top = shelf.Top + 60;
                                    Log($"차림표가 떴다 — {c.GetType().Name} · 자리 ({c.Left:0}, {c.Top:0}) · 크기 {c.ActualWidth:0}x{c.ActualHeight:0} · 보임 {c.IsVisible}");
                                    if (libParts.Length >= 4 && Enum.TryParse(libParts[3], true, out System.Windows.Input.Key libKey))
                                        Press(c, libKey);
                                }
                            }, DispatcherPriority.ApplicationIdle);
                            Log("서가에 오른쪽 단추를 누른다");
                            shelf.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0,
                                                                                         System.Windows.Input.MouseButton.Right)
                                { RoutedEvent = UIElement.MouseRightButtonUpEvent });
                        }
                    }, DispatcherPriority.ApplicationIdle);
                    string error = window.OpenLibraryForTest(libCity);
                    if (error.Length > 0) Log($"도서관 서가 실패 — {error}");
                }, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=patrons[:<명>][:story:<명>][:year:<해>][:city:<도시>] — 후원자를 그만큼 만난 것으로 두고(story 는 대본처럼 표 이름으로 더)
            // 스폰서 일람을 띄운 뒤, 휠 · 글쇠 · 굴림대 화살표로 아래 줄까지 가는지 굴림 자리를 적고 걸음마다 창을 찍는다(버그 리포트 #48).
            // city 면 도시 커맨드 길, 아니면 바다 「정보」 길.
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") is { } patronDialog
                && (patronDialog == "patrons" || patronDialog.StartsWith("patrons:")))
                window.Dispatcher.BeginInvoke(() =>
                {
                    var parts = patronDialog.Split(':');
                    int meet = parts.Length > 1 && int.TryParse(parts[1], out int m) ? m : 15;
                    int Opt(string key) => Array.IndexOf(parts, key) is int at and > 0 && at + 1 < parts.Length
                                           && int.TryParse(parts[at + 1], out int v) ? v : -1;
                    window.Dispatcher.BeginInvoke(() => ProbeList(window, "patrons", 10), DispatcherPriority.ApplicationIdle);
                    Log("스폰서 일람 — " + window.OpenPatronsForTest(meet, Opt("city"), Math.Max(0, Opt("story")), Opt("year")));
                }, DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=minigame:<fish|cube>[:city:<도시>][:secs:<초>] — 미니 게임을 띄워 두고 1초마다 WPF 프레임 · 지도 프레임 · CPU 를 적는다(버그 리포트 #49).
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") is { } miniDialog && miniDialog.StartsWith("minigame:"))
                window.Dispatcher.BeginInvoke(() => RunMinigameProbe(window, miniDialog), DispatcherPriority.ApplicationIdle);
            // CDS_DIALOG=steer:<도시>[:dir:<0~7>][:dist:<칸>][:at:<x>,<y>][:aim:<dx>,<dy>][:assist:<0|1>][:speed:<곱>][:secs:<초>] — 커서를 그 도시(항구 그림) 위에
            // 둔 것처럼 배를 몰며 0.5초마다 배 자리 · 뱃머리 · 막힘 · 어귀를 적는다. 입항 물음이 뜨면 적고 닫는다(버그 리포트 #50).
            if (Environment.GetEnvironmentVariable("CDS_DIALOG") is { } steerDialog && steerDialog.StartsWith("steer:"))
                window.Dispatcher.BeginInvoke(() => RunSteerProbe(window, steerDialog), DispatcherPriority.ApplicationIdle);
        }, DispatcherPriority.ApplicationIdle);
    }

    // ── 미니 게임 프레임 ────────────────────────────────────────────────────

    /// <summary>
    /// <c>CDS_DIALOG=minigame:&lt;fish|cube&gt;[:city:&lt;도시&gt;][:secs:&lt;초&gt;]</c>(버그 리포트 #49) — 미니 게임을 띄워 두고 1초마다
    /// WPF 프레임 수 · 가장 긴 프레임 틈 · 33ms 넘은 틈 수 · 지도(D3D) 프레임 수 · Background 우선도 지연(미니 게임 타이머가 서는 줄) ·
    /// CPU 를 적는다. 설명 · 결과 알림은 저절로 닫고, 입방체는 0.7초마다 방향키 · 스페이스를 보낸다. 그 초가 지나면 창을 닫는다.
    /// </summary>
    private static void RunMinigameProbe(WorldMapWindow window, string spec)
    {
        var parts = spec.Split(':');
        string which = parts.Length > 1 ? parts[1] : "fish";
        int Opt(string key, int fallback) => Array.IndexOf(parts, key) is int at and > 0 && at + 1 < parts.Length
                                             && int.TryParse(parts[at + 1], out int v) ? v : fallback;
        int city = Opt("city", -1), secs = Opt("secs", 12);

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var proc = System.Diagnostics.Process.GetCurrentProcess();
        TimeSpan lastCpu = proc.TotalProcessorTime, lastRender = TimeSpan.Zero;
        double lastSecond = 0, maxGap = 0, maxLag = 0, sumGap = 0;
        int frames = 0, slow = 0, second = 0;
        long lastMap = window.MapHost.FrameCount;
        bool pinging = false;
        var all = new List<double>();
        // 미니 게임 그림이 실제로 바뀐 횟수 — 캔버스 그림들의 자리 · 다각형 점 묶음이 바뀌면 한 번으로 센다.
        int moves = 0;
        double lastMove = -1, maxStill = 0;
        long lastSig = 0;
        var stills = new List<double>();
        long Signature(Window w)
        {
            long sig = 17;
            void Walk(DependencyObject node)
            {
                for (int i = 0, n = VisualTreeHelper.GetChildrenCount(node); i < n; i++)
                {
                    var child = VisualTreeHelper.GetChild(node, i);
                    if (child is UIElement { Visibility: Visibility.Visible } ui && VisualTreeHelper.GetParent(ui) is System.Windows.Controls.Canvas)
                    {
                        double l = System.Windows.Controls.Canvas.GetLeft(ui), t = System.Windows.Controls.Canvas.GetTop(ui);
                        sig = sig * 31 + (double.IsNaN(l) ? 0 : (long)(l * 16));
                        sig = sig * 31 + (double.IsNaN(t) ? 0 : (long)(t * 16));
                        if (ui is System.Windows.Shapes.Polygon poly) sig = sig * 31 + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(poly.Points);
                        if (ui is System.Windows.Controls.Image img && img.Source is { } src) sig = sig * 31 + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(src);
                    }
                    Walk(child);
                }
            }
            Walk(w);
            return sig;
        }

        void OnRender(object? sender, EventArgs e)
        {
            var at = ((RenderingEventArgs)e).RenderingTime;
            if (at == lastRender) return;
            if (lastRender != TimeSpan.Zero)
            {
                double gap = (at - lastRender).TotalMilliseconds;
                frames++; sumGap += gap; all.Add(gap);
                maxGap = Math.Max(maxGap, gap);
                if (gap > 33.5) slow++;
            }
            lastRender = at;

            // Background 우선도 일이 얼마나 늦게 도는지 — DispatcherTimer 의 기본 우선도가 이것이다.
            if (!pinging)
            {
                pinging = true;
                long sent = clock.ElapsedTicks;
                window.Dispatcher.BeginInvoke(() =>
                {
                    maxLag = Math.Max(maxLag, (clock.ElapsedTicks - sent) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                    pinging = false;
                }, DispatcherPriority.Background);
            }

            double now = clock.Elapsed.TotalSeconds;
            if (Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w is FishingGameDialog or CubePuzzleDialog) is { IsVisible: true } game)
            {
                long sig = Signature(game);
                if (sig != lastSig)
                {
                    if (lastMove >= 0)
                    {
                        double still = (now - lastMove) * 1000;
                        maxStill = Math.Max(maxStill, still);
                        if (still < 300) stills.Add(still);   // 손을 놓고 쉬는 틈(입방체 단추 사이)은 빼고 잰다
                    }
                    lastSig = sig; lastMove = now; moves++;
                }
            }
            else lastMove = -1;
            if (now - lastSecond < 1.0) return;
            proc.Refresh();
            var cpu = proc.TotalProcessorTime;
            long map = window.MapHost.FrameCount;
            bool open = Application.Current.Windows.OfType<Window>().Any(w => w is FishingGameDialog or CubePuzzleDialog);
            Log($"프레임 {++second}초 — 미니 게임 {(open ? "열림" : "닫힘")} · WPF {frames} · 평균 {(frames > 0 ? sumGap / frames : 0):0.0}ms · 최장 {maxGap:0.0}ms"
                + $" · 33ms 넘음 {slow} · 지도 {map - lastMap} · Background 지연 최장 {maxLag:0.0}ms · CPU {(cpu - lastCpu).TotalMilliseconds / ((now - lastSecond) * 10):0}%"
                + $" · 그림 바뀜 {moves} · 그림 멎음 최장 {maxStill:0}ms");
            lastCpu = cpu; lastMap = map; lastSecond = now;
            frames = 0; slow = 0; maxGap = 0; maxLag = 0; sumGap = 0; moves = 0; maxStill = 0;
        }
        CompositionTarget.Rendering += OnRender;

        // 설명 · 결과 알림은 저절로 닫는다. 입방체는 글쇠를 차례로 보낸다.
        System.Windows.Input.Key[] keys =
            [System.Windows.Input.Key.Left, System.Windows.Input.Key.Up, System.Windows.Input.Key.Right,
             System.Windows.Input.Key.Down, System.Windows.Input.Key.Space];
        int sentKeys = 0;
        double lastKey = 0;
        var driver = new DispatcherTimer(DispatcherPriority.Normal, window.Dispatcher) { Interval = TimeSpan.FromMilliseconds(200) };
        driver.Tick += (_, _) =>
        {
            foreach (var w in Application.Current.Windows.OfType<Window>().ToList())
            {
                if (w is ConfirmDialog && w.IsVisible) { Log($"알림을 닫는다 — [{TextOf(w)}]"); w.Close(); }
                else if (w is CubePuzzleDialog cube && w.IsVisible && clock.Elapsed.TotalSeconds - lastKey > 0.7)
                {
                    lastKey = clock.Elapsed.TotalSeconds;
                    var key = keys[sentKeys++ % keys.Length];
                    if (PresentationSource.FromVisual(cube) is { } source)
                        cube.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, source, 0, key)
                        { RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent });
                }
            }
            if (clock.Elapsed.TotalSeconds < secs) return;
            foreach (var w in Application.Current.Windows.OfType<Window>().ToList())
                if (w is FishingGameDialog or CubePuzzleDialog) { Log($"{secs}초 — 미니 게임 창을 닫는다"); w.Close(); }
        };
        driver.Start();

        var all0 = all;
        Log($"미니 게임 [{which}] 을 띄운다 — 도시 {city} · {secs}초");
        // 한 판이 일찍 끝나면(낚시가 잡어에 걸리면) 그 초가 찰 때까지 다시 띄운다. none 이면 띄우지 않고 그대로 잰다.
        var results = new List<string>();
        if (which == "none")
        {
            if (city >= 0) window.PlayMinigameForTest(which, city);
            var frame = new DispatcherFrame();
            var stop = new DispatcherTimer(TimeSpan.FromSeconds(secs), DispatcherPriority.Normal, (_, _) => frame.Continue = false, window.Dispatcher);
            Dispatcher.PushFrame(frame);
            stop.Stop();
        }
        else
            for (int round = 0; clock.Elapsed.TotalSeconds < secs; round++)
                results.Add(window.PlayMinigameForTest(which, round == 0 ? city : -1));
        string result = string.Join(" / ", results);
        driver.Stop();
        CompositionTarget.Rendering -= OnRender;
        all0.Sort();
        double P(double q) => all0.Count == 0 ? 0 : all0[Math.Min(all0.Count - 1, (int)(q * all0.Count))];
        Log($"미니 게임 끝 — {result} · 프레임 {all0.Count} · 중앙 {P(0.5):0.0}ms · 95% {P(0.95):0.0}ms · 99% {P(0.99):0.0}ms · 최장 {P(1):0.0}ms");
        stills.Sort();
        double Q(double q) => stills.Count == 0 ? 0 : stills[Math.Min(stills.Count - 1, (int)(q * stills.Count))];
        Log($"그림 바뀜 사이 — {stills.Count}번 · 중앙 {Q(0.5):0.0}ms · 95% {Q(0.95):0.0}ms · 99% {Q(0.99):0.0}ms");
    }

    // ── 바로 시작 ───────────────────────────────────────────────────────────

    /// <summary><c>sea:&lt;도시&gt;:&lt;선체 key&gt;</c> 를 풀어 바다로 든다.</summary>
    private static void RunStart(WorldMapWindow window, string start)
    {
        var parts = start.Split(':');
        // land:<도시>:<선체 key>:<x>:<y> — 배는 그 도시 앞바다에 대 두고 말을 그 칸에 세운다(CDS_HEADING · CDS_SAIL 이면 걸어간다).
        if (parts.Length == 5 && parts[0] == "land" && int.TryParse(parts[1], out int landCity)
            && double.TryParse(parts[3], System.Globalization.CultureInfo.InvariantCulture, out double landX)
            && double.TryParse(parts[4], System.Globalization.CultureInfo.InvariantCulture, out double landY))
        {
            string landError;
            try { landError = window.StartAshoreForTest(landCity, parts[2], landX, landY, (OffscreenTest.Heading ?? 0) * 2, OffscreenTest.Sail); }
            catch (Exception ex) { landError = $"{ex.GetType().Name}: {ex.Message}"; }
            Log(landError.Length == 0 ? $"육지에 섰다 — ({landX}, {landY}) · 걷기 {OffscreenTest.Sail}" : $"육지 시작 실패 — {landError}");
            return;
        }
        if (parts.Length != 3 || parts[0] != "sea" || !int.TryParse(parts[1], out int city))
        {
            Log($"CDS_START 를 못 읽었다 — [{start}] (꼴: sea:<도시 번호>:<선체 key> · land:<도시 번호>:<선체 key>:<x>:<y>)");
            return;
        }
        // 모드 「추가 선박」을 켜 둔다 — 시험 폴더(CDS_SAVEDIR)일 때만. 사람 설정은 안 건드린다(선체는 꺼져 있어도 찾힌다).
        if (OffscreenTest.SaveDir != null && !GameSettings.ExtraShips) GameSettings.ExtraShips = true;

        int heading = (OffscreenTest.Heading ?? 0) * 2;   // 8방위 → 16방위
        string error;
        try { error = window.StartAtSeaForTest(city, parts[2], heading, OffscreenTest.Sail); }
        catch (Exception ex) { error = $"{ex.GetType().Name}: {ex.Message}"; }
        Log(error.Length == 0
            ? $"바다로 들었다 — 도시 {city} · 선체 {parts[2]} · 뱃머리 {ShipRegistry.DirectionNames[heading / 2]} · 항해 {OffscreenTest.Sail}"
            : $"바로 시작 실패 — {error}");
    }

    // ── 네비게이션 ──────────────────────────────────────────────────────────

    /// <summary><c>CDS_NAV</c> — 그 도시로 자동항해를 걸고 1초마다 배 자리 · 어귀 · 뜬 창을 적는다. 창은 닫지 않는다.</summary>
    private static void RunNav(WorldMapWindow window, int city)
    {
        var host = window.MapHost;
        host.AutoSailEnded += message => Log($"자동항해 끝 — {message} · 어귀 [{string.Join(",", host.TownsAt())}]");
        string error = window.NavForTest(city);
        Log(error.Length == 0 ? $"네비게이션 — 도시 {city} 로 자동항해를 걸었다" : $"네비게이션 실패 — {error}");
        var seen = new HashSet<Window>();
        int seconds = 0;
        var watch = new DispatcherTimer(DispatcherPriority.Normal, window.Dispatcher) { Interval = TimeSpan.FromSeconds(1) };
        watch.Tick += (_, _) =>
        {
            seconds++;
            var at = host.ShipCell;
            Log($"{seconds}초 — 배 {at?.CellX:0.0},{at?.CellY:0.0} · 자동항해 {host.AutoSailing} · 마디 {host.AutoWaypointIndex + 1}/{host.AutoRouteCount}"
                + $" · 어귀 [{string.Join(",", host.TownsAt())}] · {window.ScreenStateForTest()}");
            foreach (Window w in Application.Current.Windows)
                if (!ReferenceEquals(w, window) && w.IsVisible && seen.Add(w))
                    Log($"창이 떴다 — {w.GetType().Name} · 글 [{TextOf(w)}]");
        };
        watch.Start();
    }

    // ── 커서 조타 ───────────────────────────────────────────────────────────

    /// <summary>
    /// <c>CDS_DIALOG=steer:&lt;도시&gt;[:dir:&lt;0~7&gt;][:dist:&lt;칸&gt;][:at:&lt;x&gt;,&lt;y&gt;][:aim:&lt;dx&gt;,&lt;dy&gt;][:assist:&lt;0|1&gt;][:speed:&lt;곱&gt;][:secs:&lt;초&gt;]</c>(버그 리포트 #50) —
    /// 배를 도시 칸에서 그 방위(8방위, 0 북 · 2 서 · 4 남 · 6 동 — 게임 방위 차례)로 그 칸 수만큼 떨어진 물칸(<c>at</c> 이면 그 칸)에 놓고,
    /// 커서가 도시 칸(<c>aim</c> 이면 거기서 그만큼 옮긴 칸) 위에 있는 것처럼 몬다. <c>assist</c> 는 길찾기 보정(항해사 · 나침반)을 켜고 끄고, <c>speed</c> 는 걸음에 곱한다(빠른 배 흉내).
    /// 0.5초마다 배 상태를 적고, 입항 물음이 뜨면 걸린 초와 함께 적은 뒤 닫고 끝낸다. 그 초(기본 40)가 지나도 안 뜨면 「안 떴다」로 끝낸다. 입항 물음이 아닌 창(어귀 밖에서 뜬 것)은 닫고 이어 간다.
    /// </summary>
    private static void RunSteerProbe(WorldMapWindow window, string spec)
    {
        var host = window.MapHost;
        var parts = spec.Split(':');
        if (parts.Length < 2 || !int.TryParse(parts[1], out int city)) { Log($"steer 를 못 읽었다 — [{spec}]"); return; }
        string? Opt(string key) => Array.IndexOf(parts, key) is int at and > 0 && at + 1 < parts.Length ? parts[at + 1] : null;
        (double, double)? Pair(string key) => Opt(key)?.Split(',') is [var a, var b]
            && double.TryParse(a, System.Globalization.CultureInfo.InvariantCulture, out double x)
            && double.TryParse(b, System.Globalization.CultureInfo.InvariantCulture, out double y) ? (x, y) : null;
        int dir = int.TryParse(Opt("dir"), out int d) ? d & 7 : 0;
        double dist = double.TryParse(Opt("dist"), System.Globalization.CultureInfo.InvariantCulture, out double far) ? far : 12;
        int secs = int.TryParse(Opt("secs"), out int s) ? s : 40;
        if (Opt("assist") is { } assist) host.TestPathAssist = assist == "1";
        if (double.TryParse(Opt("speed"), System.Globalization.CultureInfo.InvariantCulture, out double speed)) host.TestStepScale = speed;

        if (!GameMapCoords.TryCityCell(city, out double cx, out double cy)) { Log($"steer — 도시 {city} 자리를 모른다"); return; }
        // 게임 방위는 반시계다 — 0 북, 2 서, 4 남, 6 동.
        double a = dir * Math.PI / 4;
        var (sx, sy) = Pair("at") ?? (cx - Math.Sin(a) * dist, cy - Math.Cos(a) * dist);
        if (!host.PlaceAtSea(sx, sy, waterOnly: true)) { Log($"steer — ({sx:0.0}, {sy:0.0}) 둘레에 물칸이 없다"); return; }
        var (ax, ay) = Pair("aim") ?? (0, 0);
        host.SteerTo(dir * 2 + 8 & 0xF);           // 닻을 올리고 도시 쪽으로 뱃머리를 둔다
        host.TestCursorCell = (cx + ax, cy + ay);
        Log($"커서 조타 — 도시 {city} 칸 {cx:0.00},{cy:0.00} · 커서 {cx + ax:0.00},{cy + ay:0.00} · 보정 {host.PathAssist} · {host.SteerStateForTest}");

        var clock = System.Diagnostics.Stopwatch.StartNew();
        double nextLog = 0;
        var watch = new DispatcherTimer(DispatcherPriority.Normal, window.Dispatcher) { Interval = TimeSpan.FromMilliseconds(100) };
        watch.Tick += (_, _) =>
        {
            double t = clock.Elapsed.TotalSeconds;
            foreach (Window w in Application.Current.Windows)
            {
                if (ReferenceEquals(w, window) || !w.IsVisible) continue;
                Log($"{t:0.0}초 — 창이 떴다 {w.GetType().Name} · 글 [{TextOf(w)}] · {host.SteerStateForTest} · 어귀 [{string.Join(",", host.TownsAt())}]");
                // 입항 물음이 아닌 창(날 눈금 · 사건 알림)은 닫고 이어 간다.
                if (host.TownsAt().Count == 0) { w.Close(); continue; }
                watch.Stop();
                host.TestCursorCell = null;
                Log($"커서 조타 끝 — 입항 물음 {t:0.0}초");
                w.Close();
                return;
            }
            if (t >= nextLog)
            {
                nextLog += 0.5;
                Log($"{t:0.0}초 — {host.SteerStateForTest} · 어귀 [{string.Join(",", host.TownsAt())}] · {window.ScreenStateForTest()}");
            }
            if (t < secs) return;
            watch.Stop();
            host.TestCursorCell = null;
            Log($"커서 조타 끝 — {secs}초 안에 입항 물음이 안 떴다");
        };
        watch.Start();
    }

    // ── 타이틀 글쇠 ─────────────────────────────────────────────────────────

    /// <summary><c>CDS_TITLE</c> 의 글쇠를 차례로 누르고, 뜨는 창을 지켜본다(<c>CDS_AUTOKEY</c>).</summary>
    private static void RunTitleKeys(WorldMapWindow window, string spec)
    {
        var keys = new Queue<System.Windows.Input.Key>();
        foreach (string name in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (Enum.TryParse(name, true, out System.Windows.Input.Key key)) keys.Enqueue(key);
            else Log($"CDS_TITLE 글쇠를 못 읽었다 — [{name}]");
        System.Windows.Input.Key? auto = Environment.GetEnvironmentVariable("CDS_AUTOKEY") is { } autoName
                                         && Enum.TryParse(autoName, true, out System.Windows.Input.Key a) ? a : null;

        Log($"세이브 자리 — {Engine.GameSave.Census()}");
        var seen = new HashSet<Window>();
        int ticks = 0;
        var watch = new DispatcherTimer(DispatcherPriority.Normal, window.Dispatcher) { Interval = TimeSpan.FromMilliseconds(500) };
        watch.Tick += (_, _) =>
        {
            ticks++;
            foreach (Window w in Application.Current.Windows)
            {
                if (ReferenceEquals(w, window) || !w.IsVisible || !seen.Add(w)) continue;
                Log($"창이 떴다 — {w.GetType().Name} · 제목 [{w.Title}] · 주인 {w.Owner?.GetType().Name ?? "없음"} · 자리 ({w.Left:0}, {w.Top:0}) · 이름 [{System.Windows.Automation.AutomationProperties.GetName(w).Replace('\n', ' ')}] · 글 [{TextOf(w)}]");
                if (auto is { } send)
                {
                    var target = w;
                    var later = new DispatcherTimer(DispatcherPriority.Normal, window.Dispatcher) { Interval = TimeSpan.FromMilliseconds(700) };
                    later.Tick += (_, _) =>
                    {
                        later.Stop();
                        if (!target.IsVisible) return;
                        Log($"{target.GetType().Name} 에 {send} 를 보낸다");
                        window.Dispatcher.BeginInvoke(() => Press(target, send));
                    };
                    later.Start();
                }
            }
            if (ticks % 2 == 0)
            {
                if (keys.Count > 0)
                {
                    var key = keys.Dequeue();
                    Log($"타이틀 글쇠 {key}");
                    // 엔터가 띄우는 창(ShowDialog)은 닫힐 때까지 안 돌아온다 — 이 시계가 멎지 않게 따로 부른다.
                    window.Dispatcher.BeginInvoke(() => Log($"타이틀 글쇠 {key} 가 돌아왔다 → {window.TitleKeyForTest(key)}"));
                }
                else Log($"화면 — {window.ScreenStateForTest()} · 마지막 불러오기 [{Engine.GameSave.LastLoadOutcome}]");
            }
        };
        watch.Start();
    }

    /// <summary>창에 글쇠 하나를 미리보기 · 누름 차례로 쏜다(창이 활성이 아니어도 그 창의 처리기가 받는다).</summary>
    private static void Press(Window w, System.Windows.Input.Key key)
    {
        var source = PresentationSource.FromVisual(w);
        if (source == null) return;
        var target = (IInputElement?)System.Windows.Input.Keyboard.FocusedElement is DependencyObject d && Window.GetWindow(d) == w
            ? (IInputElement)System.Windows.Input.Keyboard.FocusedElement : w;
        var preview = new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, source, 0, key)
            { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent };
        target.RaiseEvent(preview);
        if (preview.Handled) return;
        target.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, source, 0, key)
            { RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent });
    }

    /// <summary>
    /// 떠 있는 목록 창(<see cref="ListPickDialog"/>)을 주인 안으로 옮기고 굴림 자리를 잰다 — 처음 · 휠 세 번 · 맨 위로 돌려 아래
    /// 글쇠 열네 번 · 맨 위로 돌려 굴림대 아래 화살표 다섯 번. 걸음마다 창을 <c>&lt;이름&gt;-&lt;걸음&gt;.png</c> 로 찍고, 끝에 Esc 로 닫는다.
    /// 창이 아직 안 떴으면 0.5초마다 <paramref name="tries"/> 번 더 찾는다.
    /// </summary>
    private static void ProbeList(WorldMapWindow window, string name, int tries)
    {
        var dlg = Application.Current.Windows.OfType<ListPickDialog>().FirstOrDefault(w => w.IsVisible);
        if (dlg == null)
        {
            if (tries <= 0) { Log("목록 창을 못 찾았다"); return; }
            // 도시에 들 때 뜨는 그림 · 쪽지 창이 막고 있으면 Enter 로 넘긴다(도시 커맨드 길).
            var blocking = Application.Current.Windows.OfType<Window>()
                .LastOrDefault(w => w.IsVisible && w is not WorldMapWindow && w is not CityPicView && w.GetType().Name is not ("FleetLabelWindow" or "QuestButton"));
            Log($"목록 창을 기다린다 — 떠 있는 창 {string.Join(",", Application.Current.Windows.OfType<Window>().Where(w => w.IsVisible).Select(w => w.GetType().Name))}"
                + (blocking != null ? $" · {blocking.GetType().Name} 에 Enter" : ""));
            if (blocking != null) Press(blocking, System.Windows.Input.Key.Enter);
            var again = new DispatcherTimer(DispatcherPriority.ApplicationIdle, window.Dispatcher) { Interval = TimeSpan.FromSeconds(0.5) };
            again.Tick += (_, _) => { again.Stop(); ProbeList(window, name, tries - 1); };
            again.Start();
            return;
        }
        dlg.Left = window.Left + 60;
        dlg.Top = window.Top + 30;

        var view = Descendants(dlg).OfType<System.Windows.Controls.ScrollViewer>().FirstOrDefault();
        if (view == null) { Log("목록 창에 두루마리 칸이 없다"); return; }
        var bar = (view.Parent as System.Windows.Controls.Grid)?.Children.OfType<FrameworkElement>().FirstOrDefault(e => !ReferenceEquals(e, view));
        var down = (bar as System.Windows.Controls.Grid)?.Children.OfType<FrameworkElement>().LastOrDefault();
        string State() =>
            $"창 {dlg.ActualWidth:0}x{dlg.ActualHeight:0} · 주인 {dlg.Owner?.GetType().Name}"
            + $" · 줄 {((view.Content as System.Windows.Controls.Border)?.Child as System.Windows.Controls.Panel)?.Children.Count} · 칸 높이 {view.ViewportHeight:0} / 전체 {view.ExtentHeight:0}"
            + $" · 굴림 {view.VerticalOffset:0} / {view.ScrollableHeight:0} · 굴림대 {bar?.Visibility}";

        var steps = new List<(string Step, Action Act)>
        {
            ("처음", () => { }),
            ("휠", () =>
            {
                for (int i = 0; i < 3; i++)
                    ((UIElement)view.Content).RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, -120)
                        { RoutedEvent = System.Windows.Input.Mouse.MouseWheelEvent });
            }),
            ("글쇠", () =>
            {
                view.ScrollToTop();
                for (int i = 0; i < 14; i++) Press(dlg, System.Windows.Input.Key.Down);
            }),
            ("화살표", () =>
            {
                view.ScrollToTop();
                for (int i = 0; i < 5; i++)
                    down?.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0,
                                                                                    System.Windows.Input.MouseButton.Left)
                        { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
            }),
        };
        int k = 0;
        var timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle, window.Dispatcher) { Interval = TimeSpan.FromSeconds(0.6) };
        timer.Tick += (_, _) =>
        {
            if (k > 0)
            {
                // 앞 걸음의 결과 — 그림이 다 그려진 뒤에 잰다.
                Log($"{name} {steps[k - 1].Step} — {State()}");
                SavePng(dlg, Path.Combine(OffscreenTest.OutputFolder, $"{name}-{k - 1}-{steps[k - 1].Step}.png"));
            }
            if (k == steps.Count)
            {
                timer.Stop();
                Press(dlg, System.Windows.Input.Key.Escape);
                Log($"{name} 창을 닫았다");
                return;
            }
            steps[k++].Act();
        };
        timer.Start();
    }

    /// <summary>새로 뜨는 창마다 글을 기록에 적고 <c>창-&lt;번호&gt;.png</c>(기록 폴더)로 찍은 뒤 Enter 를 보낸다.</summary>
    private static void ShootAndEnter(WorldMapWindow window)
    {
        var seen = new HashSet<Window>();
        int shot = 0;
        var watch = new DispatcherTimer(DispatcherPriority.Normal, window.Dispatcher) { Interval = TimeSpan.FromMilliseconds(400) };
        watch.Tick += (_, _) =>
        {
            var w = Application.Current.Windows.OfType<Window>().LastOrDefault(
                x => x.IsVisible && x is not WorldMapWindow && x is not CityPicView && x.GetType().Name is not ("FleetLabelWindow" or "QuestButton") && !seen.Contains(x));
            if (w == null) return;
            seen.Add(w);
            if (w is LiveMapWindow)
            {
                // 지도는 다 그려지고 이름이 켜진 참 · 꺼진 참을 다 담게 잇달아 찍고 닫는다.
                int frame = 0;
                var film = new DispatcherTimer(DispatcherPriority.Normal, window.Dispatcher) { Interval = TimeSpan.FromMilliseconds(470) };
                film.Tick += (_, _) =>
                {
                    SavePng(w, Path.Combine(Environment.GetEnvironmentVariable("CDS_SHOT_DIR") ?? AppContext.BaseDirectory, $"map-{++frame}.png"));
                    if (frame < 4) return;
                    film.Stop();
                    if (Environment.GetEnvironmentVariable("CDS_MAPSAIL") == "1") Log($"지도에서 자동이동 → [{((LiveMapWindow)w).SailToBlinkForTest()}]");
                    else w.Close();
                };
                film.Start();
                Log("세계지도가 떴다");
                return;
            }
            Log($"창 {++shot} {w.GetType().Name} — {System.Windows.Automation.AutomationProperties.GetName(w)} {TextOf(w)}");
            SavePng(w, Path.Combine(Environment.GetEnvironmentVariable("CDS_SHOT_DIR") ?? AppContext.BaseDirectory, $"dlg-{shot}.png"));
            // 「세계지도를 본다」가 달린 창이면 그 단추로 옮겨 누르고, 지도가 닫힌 뒤 「확인」으로 넘긴다.
            if (System.Windows.Automation.AutomationProperties.GetName(w).Contains("비슷한 소문"))
                window.Dispatcher.BeginInvoke(() =>
                {
                    Press(w, System.Windows.Input.Key.Right);
                    Press(w, System.Windows.Input.Key.Enter);
                    Press(w, System.Windows.Input.Key.Left);
                    Press(w, System.Windows.Input.Key.Enter);
                });
            else window.Dispatcher.BeginInvoke(() => Press(w, System.Windows.Input.Key.Enter));
        };
        watch.Start();
    }

    /// <summary>창 하나만 PNG 로 적는다.</summary>
    private static void SavePng(Window w, string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var stream = File.Create(path);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(Render(w)));
            png.Save(stream);
        }
        catch (Exception ex) { Log($"창 그림 실패 {path} — {ex.Message}"); }
    }

    /// <summary>눈에 보이는 나무를 다 훑는다.</summary>
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }

    /// <summary>창 안의 글(TextBlock · 글 상자)을 이어 붙인다 — 기록용.</summary>
    private static string TextOf(DependencyObject root)
    {
        var parts = new List<string>();
        void Walk(DependencyObject node)
        {
            switch (node)
            {
                case System.Windows.Controls.TextBlock t when !string.IsNullOrWhiteSpace(t.Text): parts.Add(t.Text.Trim()); break;
                case System.Windows.Controls.TextBox b when !string.IsNullOrWhiteSpace(b.Text): parts.Add(b.Text.Trim()); break;
            }
            int n = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < n; i++) Walk(VisualTreeHelper.GetChild(node, i));
        }
        Walk(root);
        string all = string.Join(" | ", parts).Replace('\n', ' ');
        return all.Length > 400 ? all[..400] + "…" : all;
    }

    // ── 찍고 끄기 ───────────────────────────────────────────────────────────

    /// <summary><c>CDS_SHOT</c> 의 차례대로 찍고, 마지막 것을 찍으면 창을 닫는다.</summary>
    private static void ScheduleShots(WorldMapWindow window)
    {
        if (OffscreenTest.Shot is not { } spec) return;
        var shots = new List<(string Path, double Seconds)>();
        foreach (string item in spec.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            // 경로에 드라이브 콜론(C:)이 있으니 마지막 콜론으로 가른다.
            int at = item.LastIndexOf(':');
            if (at <= 1 || !double.TryParse(item[(at + 1)..], System.Globalization.CultureInfo.InvariantCulture, out double seconds))
            {
                Log($"CDS_SHOT 을 못 읽었다 — [{item}] (꼴: <png 경로>:<초>)");
                continue;
            }
            shots.Add((item[..at], seconds));
        }
        shots.Sort((a, b) => a.Seconds.CompareTo(b.Seconds));
        if (shots.Count == 0) return;

        var clock = System.Diagnostics.Stopwatch.StartNew();
        int next = 0;
        void Arm()
        {
            var (path, seconds) = shots[next];
            var wait = TimeSpan.FromSeconds(Math.Max(0, seconds - clock.Elapsed.TotalSeconds));
            var timer = new DispatcherTimer(DispatcherPriority.Normal, window.Dispatcher) { Interval = wait };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                Save(window, path, () =>
                {
                    if (++next < shots.Count) { Arm(); return; }
                    Log("CDS_SHOT 을 다 찍었다 — 창을 닫는다");
                    window.Close();
                });
            };
            timer.Start();
        }
        Arm();
    }

    // ── 스냅샷 ─────────────────────────────────────────────────────────────

    /// <summary>
    /// 지금 화면을 PNG 로 적는다. 지도가 돌고 있으면 다음 프레임의 백버퍼를 받아 겹친다.
    /// 다 적으면 <paramref name="done"/>.
    /// </summary>
    public static void Save(WorldMapWindow window, string path, Action? done)
    {
        var host = window.MapHost;
        bool finished = false;
        void Finish(byte[]? map, int w, int h)
        {
            if (finished) return;
            finished = true;
            try
            {
                Compose(window, map, w, h, path);
                Log($"스냅샷 {path}{(map is { Length: > 0 } ? $" (지도 {w}x{h})" : " (지도 없음)")}");
            }
            catch (Exception ex) { Log($"스냅샷 실패 {path} — {ex.GetType().Name}: {ex.Message}"); }
            done?.Invoke();
        }

        if (!host.IsVisible || host.FrameCount == 0 || host.ActualWidth <= 0)
        {
            Finish(null, 0, 0);
            return;
        }
        var timeout = new DispatcherTimer(DispatcherPriority.Normal, window.Dispatcher) { Interval = GrabWait };
        timeout.Tick += (_, _) => { timeout.Stop(); Finish(null, 0, 0); };
        timeout.Start();
        // 프레임 안(CompositionTarget.Rendering)에서 불린다 — 그리는 일은 한 박자 뒤로 미룬다.
        host.GrabNextFrame((pixels, w, h) => window.Dispatcher.BeginInvoke(() =>
        {
            timeout.Stop();
            Finish(pixels, w, h);
        }));
    }

    /// <summary>창 그림 + 지도 백버퍼 + 딸린 창을 한 장에 겹쳐 적는다(임시 파일에 적고 옮겨 반쯤 적힌 파일이 안 보이게).</summary>
    private static void Compose(WorldMapWindow window, byte[]? map, int mapW, int mapH, string path)
    {
        var dpi = VisualTreeHelper.GetDpi(window);
        double width = window.ActualWidth, height = window.ActualHeight;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(window.Background ?? Brushes.Black, null, new Rect(0, 0, width, height));
            dc.DrawImage(Render(window), new Rect(0, 0, width, height));

            // 지도는 자식 창(D3D)이라 WPF 그림에는 비어 나온다 — 그 자리에 백버퍼를 얹는다. 실제 화면도 지도가 WPF 위에 뜬다.
            if (map is { Length: > 0 } && mapW > 0 && mapH > 0 && window.MapHost.IsVisible)
            {
                var image = BitmapSource.Create(mapW, mapH, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY,
                                                PixelFormats.Bgr32, null, map, mapW * 4);
                var at = window.MapHost.TransformToAncestor(window).Transform(new Point(0, 0));
                dc.DrawImage(image, new Rect(at.X, at.Y, mapW / dpi.DpiScaleX, mapH / dpi.DpiScaleY));
            }

            // 딸린 창(도시 화면 · 대화 창 · 쪽지)은 제 자리에 — 주인 창에 견준 자리로 놓는다.
            foreach (var owned in Owned(window))
            {
                if (owned.ActualWidth <= 0 || owned.ActualHeight <= 0) continue;
                dc.DrawImage(Render(owned), new Rect(owned.Left - window.Left, owned.Top - window.Top,
                                                     owned.ActualWidth, owned.ActualHeight));
            }
        }

        var shot = new RenderTargetBitmap((int)Math.Ceiling(width * dpi.DpiScaleX), (int)Math.Ceiling(height * dpi.DpiScaleY),
                                          96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        shot.Render(visual);

        string full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        string temp = full + ".part";
        using (var stream = File.Create(temp))
        {
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(shot));
            png.Save(stream);
        }
        File.Move(temp, full, overwrite: true);
    }

    /// <summary>창 하나를 실픽셀로 그린다.</summary>
    private static BitmapSource Render(Window window)
    {
        var dpi = VisualTreeHelper.GetDpi(window);
        var bitmap = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(window.ActualWidth * dpi.DpiScaleX)),
                                            Math.Max(1, (int)Math.Ceiling(window.ActualHeight * dpi.DpiScaleY)),
                                            96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        bitmap.Render(window);
        return bitmap;
    }

    /// <summary>보이는 딸린 창 — 주인부터 깊이 딸린 것 차례(위에 뜨는 것이 나중).</summary>
    private static IEnumerable<Window> Owned(Window owner)
    {
        foreach (Window w in owner.OwnedWindows)
        {
            if (!w.IsVisible) continue;
            yield return w;
            foreach (var sub in Owned(w)) yield return sub;
        }
    }

    // ── 포커스 안 뺏기 ─────────────────────────────────────────────────────

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWindowsHookExW(int idHook, HookProc proc, IntPtr module, uint threadId);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    private const int WhCbt = 5, HcbtActivate = 5;

    private static HookProc? _cbt;     // 대리자가 GC 에 걷히지 않게 들고 있는다
    private static IntPtr _cbtHook;

    /// <summary>
    /// 이 실(UI 스레드)의 창이 <b>활성이 되지 않게</b> 한다 — CBT 훅이 <c>HCBT_ACTIVATE</c> 를 막는다. 대화 창 · 도시 화면이
    /// <c>Activate()</c> 를 불러도 사람이 쓰던 창의 포커스가 그대로다. 창이 활성이 아니니 게임도 커서로 배를 몰지 않는다(SyncMouse).
    /// </summary>
    private static void BlockActivation()
    {
        if (_cbtHook != IntPtr.Zero) return;
        _cbt = (code, wParam, lParam) => code == HcbtActivate ? 1 : CallNextHookEx(_cbtHook, code, wParam, lParam);
        _cbtHook = SetWindowsHookExW(WhCbt, _cbt, IntPtr.Zero, GetCurrentThreadId());
        if (_cbtHook == IntPtr.Zero) Log($"활성 막기 훅을 못 걸었다 (Win32 {Marshal.GetLastWin32Error()})");
    }

    // ── 기록 ──────────────────────────────────────────────────────────────

    /// <summary>시험 기록 한 줄 — <c>OutputFolder\cds_test.log</c>.</summary>
    public static void Log(string line)
    {
        try
        {
            Directory.CreateDirectory(OffscreenTest.OutputFolder);
            File.AppendAllText(Path.Combine(OffscreenTest.OutputFolder, "cds_test.log"),
                               $"{DateTime.Now:HH:mm:ss.fff} [{Environment.ProcessId}] {line}{Environment.NewLine}");
        }
        catch { /* 기록을 못 남겨도 시험은 돈다 */ }
    }
}
