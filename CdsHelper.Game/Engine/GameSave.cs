using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using CdsHelper.Support.Local.Models;
using CdsHelper.Support.Local.Helpers;

namespace CdsHelper.Game.Engine;

/// <summary>
/// 함대 창 게임의 세이브. 소지금·날짜·있는 도시·배운 기술을 적어 둔다.
/// </summary>
/// <remarks>
/// 파일 이름은 원본과 같은 <c>SAVEDATA.CDS</c> 지만 <b>게임 폴더에는 쓰지 않는다</b> —
/// 거기 있는 것은 진짜 게임 세이브라 덮어쓰면 그 판이 날아간다. 그래서 설정 파일과 같은
/// 자리(<c>%APPDATA%\CdsHelper</c>)에 둔다. 속은 게임 형식이 아니라 우리 것(JSON)이다.
/// </remarks>
public static class GameSave
{
    // 한글이 \uXXXX 로 깨져 보이지 않게 그대로 적는다(사람이 열어 볼 파일이다).
    private static readonly JsonSerializerOptions Pretty = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// 이 판부터 <c>Supplies</c> 의 식량·물이 <b>통이 아니라 단위</b>로 적힌다(한 통이 열).
    /// </summary>
    public const int SupplyUnitsFrom = 16;

    /// <summary>이 판부터 <c>ShipStats</c> 에 포탑수·대포가 함께 적힌다.</summary>
    public const int GunsInStatsFrom = 18;

    /// <summary>이 판부터 <b>주인공 이름</b>도 적는다 — 모험 중단 창이 이름을 부른다.</summary>
    public const int NameFrom = 24;

    /// <summary>
    /// 이 판부터 <b>얼굴과 운명 코드</b>도 적는다 — 초상화와 여급 궁합이 여기서 온다.
    /// </summary>
    /// <remarks>
    /// 그 앞 세이브에는 둘 다 없다. 얼굴은 0 으로 두고, 운명 코드는 얼굴 번호로 물러선다 —
    /// 새 게임이 앞의 열여섯만 고르게 해서 그때까지는 둘이 같은 값이었다.
    /// </remarks>
    public const int FaceFrom = 25;

    /// <summary>나라 적대도와 열린 문이 적히기 시작한 판.</summary>
    public const int StandingFrom = 26;

    /// <summary>이 판부터 함대에 남은 해상재해(쥐·괴혈병·전염병)도 적는다.</summary>
    public const int AilmentsFrom = 27;

    /// <summary>이 판부터 대열(함대 <c>+0xDC</c>)과 배마다 승원(편성)도 적는다.</summary>
    public const int FormationFrom = 28;

    /// <summary>이 판부터 모항(새 판을 연 도시)도 적는다 — 항구 발표가 모항에서만 된다.</summary>
    public const int HomePortFrom = 29;

    /// <summary>
    /// 이 판부터 발견물 아이템은 <b>발표할 때</b> 소지품에 든다(<see cref="GameInfo.VirtualItems"/>).
    /// 앞 판은 발견할 때 넣어 두었으므로, 아직 안 알린 발견물의 아이템을 한 벌씩 걷어 낸다.
    /// </summary>
    public const int VirtualItemsFrom = 30;

    /// <summary>이 판부터 <c>ShipStats</c> 에 마스트의 돛도 함께 적힌다.</summary>
    public const int SailsInStatsFrom = 19;

    /// <summary>
    /// 이 판부터 <c>Ships</c> · <c>Docked</c> 에 <b>선체 이름</b>이 적힌다 — 지금 적는 판이다.
    /// </summary>
    /// <remarks>
    /// 앞 판은 여기에 배 이름(「산티아고」)을 적어, 불러오면 선체를 못 찾아 배가 몽땅 버려지고 새 카라벨 한 척이
    /// 섰다(개조가 풀리고 척수가 줄었다). 앞 판을 열 때는 적어 둔 값으로 선체를 가늠한다
    /// (<see cref="Support.Local.Models.Player.RestoreFleet"/> 의 <c>hullNames</c>).
    /// </remarks>
    public const int HullNamesFrom = 31;

    /// <summary>
    /// 이 판부터 세이브 <b>글 전체</b>에 봉인(<c>DevSeal</c>)이 붙고, 개발 기능으로 고친 기록(<c>DevMarks</c>)이 적힌다 — 지금 적는 판이다.
    /// 이 판 이상인데 봉인이 없거나 안 맞으면 손으로 고친 것으로 보고 「tampered」를 붙인다. 앞 판은 따지지 않는다.
    /// </summary>
    public const int DevSealFrom = 32;

    /// <summary>
    /// 적어 둔 것을 지운다 — 은퇴시킬 때다(원본은 새 게임의 「삭제한다」에서도 지운다 — 우리는 그 줄을 「남겨 둔다」로 바꿨다).
    /// </summary>
    /// <remarks>
    /// 원본은 <c>0x0045F8F2</c> 에서 <c>C:SAVEDATA.CDS</c> · <c>C:SAVEDATA.TMP</c> ·
    /// <c>C:ACCDATA.CDS</c> 셋을 지운다. 우리 것은 한 파일뿐이고, <b>게임 폴더의
    /// SAVEDATA.CDS 는 건드리지 않는다</b> — 그쪽은 우리 것이 아니라 읽기만 한다.
    /// </remarks>
    public static bool Delete()
    {
        try
        {
            if (File.Exists(Path)) File.Delete(Path);
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    /// <summary>세이브 파일 자리.</summary>
    public static string Path => UserDataFolder.Combine("SAVEDATA.CDS");

    /// <summary>
    /// <b>중단저장</b> 자리 — 원본의 <c>SAVEDATA.TMP</c>(<c>0x00537644</c>, 포인터 <c>0x0056877C</c>)다.
    /// </summary>
    /// <remarks>
    /// 원본의 「게임 중단」(<c>0x004791D0</c> — 바다 「기능」 <c>0x0048B771</c> · 남의 나라 여관 <c>0x004A27E4</c>)은
    /// 이 파일만 지우고 다시 적는다. <c>SAVEDATA.CDS</c> 는 건드리지 않는다. 로드(<c>0x00478A60</c>)는 이 파일을 <b>먼저</b> 찾고,
    /// 있으면 그것을 연 뒤 <b>지우고</b> 「아직 저장 안 됨」을 세운다(<c>0x00478E17</c>~<c>0x00478E2B</c>) — 한 번만 이어 할 수 있다.
    /// 여느 저장(끝 <c>0x00479101</c>~)은 이 파일과 <c>SAVEDATA.CDS</c> 를 함께 지운 뒤 <c>SAVEDATA.CDS</c> 를 적는다.
    /// 예전에는 중단도 <see cref="Path"/> 와 손으로 적은 칸에 적어 일반 세이브를 덮었다(버그 리포트 #21).
    /// </remarks>
    public static string SuspendPath => UserDataFolder.Combine("SAVEDATA.TMP");

    /// <summary>세이브 목록의 「도시」 칸 — 도시 이름, 도시 밖이면 배에서 내려 있던 세이브는 「육지」, 아니면 「바다」.</summary>
    public static string PlaceOf(Data d) =>
        !string.IsNullOrEmpty(d.CityName) ? d.CityName : d.AshoreX != null ? "육지" : "바다";

    /// <summary>열려는 파일이 중단저장 자리인지.</summary>
    public static bool IsSuspendFile(string? file) =>
        !string.IsNullOrEmpty(file)
        && string.Equals(System.IO.Path.GetFullPath(file), System.IO.Path.GetFullPath(SuspendPath),
                         StringComparison.OrdinalIgnoreCase);

    /// <summary>중단저장을 지운다 — 이어 하기로 연 뒤(원본 <c>0x00478E26</c>)다. 지웠거나 없으면 true.</summary>
    public static bool DeleteSuspend()
    {
        try
        {
            if (File.Exists(SuspendPath)) File.Delete(SuspendPath);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// 예전 <b>자동저장</b> 파일 자리 — 한 칸을 덮어쓰던 때의 것이다.
    /// </summary>
    /// <remarks>
    /// 지금은 <see cref="AutoDirectory"/> 에 열 칸을 돌려 적는다. 이 파일이 남아 있으면 목록에
    /// 한 칸으로 끼워 보여 주고, 칸 수를 넘으면 가장 오래된 것처럼 지운다.
    /// </remarks>
    public static string AutoPath => UserDataFolder.Combine("AUTOSAVE.CDS");

    /// <summary>
    /// <b>자동저장</b> 칸들을 두는 폴더 — 손으로 적은 <see cref="Path"/> 와 따로 둔다.
    /// </summary>
    /// <remarks>
    /// 원본에 없는 것이다. 입항할 때마다 새 칸에 적고, <see cref="AutoSlots"/> 개를 넘으면
    /// 가장 오래된 칸부터 지운다. 첫 화면의 <b>CONTINUE</b> 가 이 칸들을 목록으로 보여 준다.
    /// </remarks>
    public static string AutoDirectory => UserDataFolder.Combine("autosave");

    /// <summary>자동저장을 들고 있는 칸 수.</summary>
    public const int AutoSlots = 10;

    /// <summary>
    /// <b>손으로 적은 세이브</b>의 지난 칸들을 두는 폴더 — 적을 때마다 새 칸이 하나 생긴다.
    /// </summary>
    /// <remarks>
    /// 원본은 세이브가 한 파일뿐이라 적으면 앞의 것이 사라진다. 우리는 <see cref="Path"/>(늘 가장 새 것)에 적으면서
    /// 같은 것을 여기에도 한 칸 남기고, <see cref="ManualSlots"/> 개를 넘으면 가장 오래된 칸부터 지운다.
    /// 첫 화면의 <b>LOAD GAME</b> 과 게임 안의 「로드」가 이 칸들을 목록으로 보여 준다.
    /// </remarks>
    public static string ManualDirectory => UserDataFolder.Combine("save");

    /// <summary>손으로 적은 세이브를 들고 있는 칸 수 — 다섯이던 것을 열로 늘렸다.</summary>
    public const int ManualSlots = 10;

    /// <summary>
    /// <b>고른 칸</b>(모드 「세이브 칸 고르기」)을 두는 폴더 — 돌려 쓰는 <see cref="ManualDirectory"/> 와 따로 둔다.
    /// </summary>
    /// <remarks>
    /// 원본에 없는 것이다(요청). 칸마다 이름이 정해져 있어(<c>SLOT_01.CDS</c>~) 다시 적으면 그 칸만 덮이고,
    /// 오래됐다고 지워지지 않는다 — 공주 구출 같은 장면 앞을 남겨 두고 다시 볼 수 있게.
    /// </remarks>
    public static string SlotDirectory => UserDataFolder.Combine("slot");

    /// <summary>고를 수 있는 칸 수.</summary>
    public const int PickSlots = 10;

    /// <summary>고른 칸 <paramref name="slot"/>(1부터)의 파일 자리.</summary>
    public static string SlotPath(int slot) => System.IO.Path.Combine(SlotDirectory, $"SLOT_{slot:00}.CDS");

    /// <summary>파일이 고른 칸이면 그 번호(1부터), 아니면 0.</summary>
    public static int SlotOf(string? file)
    {
        if (string.IsNullOrEmpty(file)) return 0;
        for (int i = 1; i <= PickSlots; i++)
            if (string.Equals(System.IO.Path.GetFullPath(file), System.IO.Path.GetFullPath(SlotPath(i)),
                              StringComparison.OrdinalIgnoreCase))
                return i;
        return 0;
    }

    /// <summary>고른 칸 1~<see cref="PickSlots"/> 를 차례로 — 비었거나 못 읽는 칸은 null.</summary>
    public static List<Data?> PickedSlots() =>
        [.. Enumerable.Range(1, PickSlots).Select(i => File.Exists(SlotPath(i)) ? Load(SlotPath(i)) : null)];

    private static List<string> SlotFiles() =>
        [.. Enumerable.Range(1, PickSlots).Select(SlotPath).Where(File.Exists)];

    private static string NewManualPath() => System.IO.Path.Combine(
        ManualDirectory, $"SAVE_{DateTime.Now:yyyyMMdd_HHmmss_fff}.CDS");

    private static List<string> ManualFiles()
    {
        try
        {
            return Directory.Exists(ManualDirectory) ? [.. Directory.GetFiles(ManualDirectory, "*.CDS")] : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    private static List<AutoSlot> Slots(IEnumerable<string> files) =>
        [.. files.Select(f => Load(f) is { } d ? new AutoSlot(f, d) : null)
                 .OfType<AutoSlot>()
                 .OrderByDescending(s => s.Save.SavedAt)];

    /// <summary>
    /// 손으로 적은 세이브를 <b>새것부터</b> 낸다. 깨졌거나 못 읽는 파일은 뺀다.
    /// </summary>
    /// <remarks>
    /// <see cref="Path"/> 는 가장 새 칸과 같은 것이라 겹치면 한 번만 낸다. 칸이 생기기 전에 적어 둔
    /// 세이브(칸 폴더가 비어 있다)는 <see cref="Path"/> 한 줄로 나온다.
    /// </remarks>
    public static List<AutoSlot> ManualSaves()
    {
        var slots = Slots(ManualFiles().Concat(SlotFiles()));
        if (Load() is { } latest && !slots.Any(s => s.Save.SavedAt == latest.SavedAt))
            slots = [.. slots.Append(new AutoSlot(Path, latest)).OrderByDescending(s => s.Save.SavedAt)];
        // 중단저장도 한 줄로 낸다 — 원본 로드는 이것부터 연다(0x00478ABD). 열고 나면 지워진다.
        if (Load(SuspendPath) is { } suspended)
            slots = [.. slots.Append(new AutoSlot(SuspendPath, suspended)).OrderByDescending(s => s.Save.SavedAt)];
        return slots;
    }

    /// <summary>손으로 적은 세이브(중단저장 포함)가 하나라도 있는지 — 파일만 보고 열지는 않는다.</summary>
    public static bool HasManualSave() =>
        File.Exists(Path) || File.Exists(SuspendPath) || ManualFiles().Count > 0 || SlotFiles().Count > 0;

    /// <summary><see cref="ManualSlots"/> 개를 넘는 오래된 칸을 지운다. <see cref="Path"/> 는 안 건드린다.</summary>
    private static void PruneManualSaves()
    {
        foreach (var old in Slots(ManualFiles()).Skip(ManualSlots))
        {
            try { File.Delete(old.File); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>새 자동저장 칸의 자리 — 적는 시각을 이름에 넣어 겹치지 않게 한다.</summary>
    public static string NewAutoPath() => System.IO.Path.Combine(
        AutoDirectory, $"AUTO_{DateTime.Now:yyyyMMdd_HHmmss_fff}.CDS");

    /// <summary>자동저장 칸 하나 — 파일 자리와 읽은 알맹이.</summary>
    public sealed record AutoSlot(string File, Data Save);

    /// <summary>
    /// 자동저장 칸을 <b>새것부터</b> 낸다. 깨졌거나 못 읽는 파일은 뺀다.
    /// </summary>
    public static List<AutoSlot> AutoSaves()
    {
        var files = new List<string>();
        try
        {
            if (Directory.Exists(AutoDirectory))
                files.AddRange(Directory.GetFiles(AutoDirectory, "*.CDS"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        if (File.Exists(AutoPath)) files.Add(AutoPath);

        return [.. files.Select(f => Load(f) is { } d ? new AutoSlot(f, d) : null)
                        .OfType<AutoSlot>()
                        .OrderByDescending(s => s.Save.SavedAt)];
    }

    /// <summary>자동저장이 하나라도 있는지 — 파일만 보고 열지는 않는다.</summary>
    public static bool HasAutoSave()
    {
        try
        {
            return File.Exists(AutoPath)
                || (Directory.Exists(AutoDirectory) && Directory.EnumerateFiles(AutoDirectory, "*.CDS").Any());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary><see cref="AutoSlots"/> 개를 넘는 오래된 자동저장을 지운다.</summary>
    public static void PruneAutoSaves()
    {
        foreach (var old in AutoSaves().Skip(AutoSlots))
        {
            try { File.Delete(old.File); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// 그 판의 <b>자동저장 칸과 손으로 적은 지난 칸</b>을 지운다 — 「모험 중단」에서 은퇴시키거나 삭제한 뒤다.
    /// </summary>
    /// <remarks>
    /// 원본은 세이브가 한 파일뿐이라 그것만 지우면 끝이다(<c>0x0045F8F2</c>). 우리는 자동저장 칸이 따로 있어
    /// 남겨 두면 CONTINUE 로 은퇴한 제독을 계속 놀고, 그 판에서 제 자신이 누적 캐릭터로 여관에 앉았다.
    /// 둘 다 판 표지(<c>GameId</c>)가 있으면 그것으로, 아니면 이름(이름 · 성 · 명)으로 가린다.
    /// </remarks>
    /// <returns>지운 칸 수.</returns>
    public static int DeleteAutoSavesOf(Data saved) =>
        DeleteAutoSavesOf(saved.GameId, saved.Name, saved.Family, saved.Given);

    /// <summary>지금 판의 자동저장 칸을 지운다 — 자택 「은퇴」가 부른다.</summary>
    public static int DeleteAutoSavesOf(Player player) =>
        DeleteAutoSavesOf(player.GameId, player.Name, player.Family, player.Given);

    private static int DeleteAutoSavesOf(string? gameId, string? name, string? family, string? given)
    {
        static string Key(string? s) => (s ?? "").Trim();
        bool Same(Data d) =>
            !string.IsNullOrEmpty(gameId) && !string.IsNullOrEmpty(d.GameId)
                ? d.GameId == gameId
                : (Key(name).Length > 0 || Key(family).Length > 0 || Key(given).Length > 0)
                  && Key(d.Name) == Key(name) && Key(d.Family) == Key(family)
                  && Key(d.Given) == Key(given);

        int gone = 0;
        // 손으로 적은 지난 칸(ManualDirectory)도 같이 걷는다 — 남기면 LOAD GAME 목록에서 은퇴한 제독이 되살아난다.
        // 중단저장(SAVEDATA.TMP)도 그 판 것이면 지운다 — 원본도 은퇴 · 삭제에서 함께 지운다(0x0045F909).
        foreach (var slot in AutoSaves().Concat(Slots(ManualFiles().Concat(SlotFiles()))).Concat(Slots(File.Exists(SuspendPath) ? [SuspendPath] : [])))
        {
            if (!Same(slot.Save)) continue;
            try { File.Delete(slot.File); gone++; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return gone;
    }

    /// <summary>
    /// 하드코어 판이 끝났을 때 <b>그 판의 세이브를 모두</b> 지운다 — 세이브 파일 · 자동저장 칸 · 손으로 적은 지난 칸.
    /// 원본에 없는 것이다. 세이브 파일(<see cref="Path"/>)은 그 판 것일 때만 지운다.
    /// </summary>
    /// <returns>지운 칸 수.</returns>
    public static int DeleteRun(Player player)
    {
        int gone = DeleteAutoSavesOf(player);
        if (Load(Path) is { } latest && !string.IsNullOrEmpty(latest.GameId) && latest.GameId == player.GameId && Delete())
            gone++;
        return gone;
    }

    /// <summary>적어 두는 것.</summary>
    /// <param name="Version">형식 판. 나중에 늘릴 때 본다.</param>
    /// <param name="SavedAt">적은 때(현실 시각).</param>
    /// <param name="Mates">술집에서 부하로 삼은 사람. 판 2 부터 있어 옛 세이브에서는 null 이다.</param>
    /// <param name="Met">낯을 튼 사람. 이 사람들만 술집에서 이름이 보인다.</param>
    /// <param name="Items">소지품(아이템 번호). 판 3 부터 있어 그 전 세이브에서는 null 이다.</param>
    /// <param name="Supplies">
    /// 실어 둔 보급품(식량·물·자재·탄약). 판 4 부터 있어 그 전 세이브에서는 null 이다.
    /// <b>판 16 부터 식량·물은 통이 아니라 단위</b>다 — 한 통이 열이다.
    /// </param>
    /// <param name="Discoveries">
    /// 발견한 발견물 번호(게임 표의 줄 번호). 판 5 부터 있어 그 전 세이브에서는 null 이다.
    /// </param>
    /// <param name="Contract">
    /// 맺고 있는 계약. 판 6 부터 있어 그 전 세이브에서는 null 이다(= 계약 없음).
    /// </param>
    /// <param name="Crew">
    /// 태우고 있는 선원 수. 판 7 부터 있어 그 전 세이브에서는 null 이다 — 그때는 최저 승원
    /// 수로 채운다(그 전까지 쓰던 값이 그것이다).
    /// </param>
    /// <param name="Announced">
    /// 발표한 발견물 번호. 판 8 부터 있어 그 전 세이브에서는 null 이다(= 아직 아무것도 안 알림).
    /// </param>
    /// <param name="Fame">명성. 판 8 부터 있다 — 발표로 오르기 시작해서 적어 둬야 한다.</param>
    /// <param name="Stored">자택에 맡겨 둔 것(아이템 번호). 판 9 부터 있다.</param>
    /// <param name="Savings">자택에 맡겨 둔 돈(닢). 판 10 부터 있다.</param>
    /// <param name="Ships">가진 배(선체 이름). 판 11 부터 있다 — 그 전에는 아예 안 적었다.</param>
    /// <param name="Flagship">기함이 <paramref name="Ships"/> 에서 몇째인지.</param>
    /// <param name="Docked">마을에 맡겨 둔 배 — 도시 번호마다 선체 이름들.</param>
    /// <param name="ShipHp">배마다의 지금 내구. 판 12 부터 있다 — 없으면 성한 채로 연다.</param>
    /// <param name="DockedHp">맡겨 둔 배의 지금 내구.</param>
    /// <param name="Fatigue">
    /// 선원들이 지친 만큼(0~100). 판 13 부터 있다 — 폭풍이 올리고 자택 휴양이 푼다.
    /// </param>
    /// <param name="DaysAtSea">바다에서 지낸 날수. 판 13 부터 있다.</param>
    /// <param name="ShipStats">
    /// 개조로 갈린 배마다의 값(내구·추진력·용량·중량·승원). 판 14 부터 있다 — 없으면
    /// 선체 기본값으로 연다.
    /// </param>
    /// <param name="DockedStats">맡겨 둔 배의 개조 값.</param>
    /// <param name="Morale">선원들의 사기(0~100). 판 15 부터 있다 — 없으면 꽉 찬 채로 연다.</param>
    /// <param name="ShipNames">
    /// 배마다의 이름. 판 17 부터 있다 — 없으면 선체 이름을 쓴다.
    /// </param>
    /// <param name="DockedNames">맡겨 둔 배의 이름.</param>
    /// <param name="MateBook">
    /// 부하로 삼은 사람의 됨됨이(얼굴·능력치·명성·연령). 판 20 부터 있다 — 그 전
    /// 세이브에서는 null 이라 게임 세이브를 뒤져 채운다.
    /// </param>
    /// <param name="Closeness">
    /// 후원자마다의 친밀도(0~100). 판 26 부터 있다 — 없으면 다들 0 에서 시작한다.
    /// </param>
    /// <remarks>
    /// 판 18 부터 <c>ShipStats</c> 에 포탑수·대포갈래·대포수가 함께 적힌다. 그 앞 세이브는
    /// 그 칸이 비어(0·0·0) 들어오므로 <b>선체 기본값으로 되살린다</b> —
    /// <see cref="Support.Local.Models.Player.RestoreFleet"/> 의 <c>gunsInStats</c>.
    /// </remarks>
    public sealed record Data(
        int Version, DateTime SavedAt, int Gold, DateTime Date,
        int CityId, string CityName, Dictionary<string, int> Skills, List<int> Hints,
        List<string>? Mates = null, List<string>? Met = null,
        List<int>? Items = null, List<int>? Supplies = null,
        List<int>? Discoveries = null, Deal? Contract = null, int? Crew = null,
        List<int>? Announced = null, int? Fame = null, List<int>? Stored = null,
        int? Savings = null, List<string>? Ships = null, int Flagship = 0,
        Dictionary<int, List<string>>? Docked = null,
        List<int>? ShipHp = null, Dictionary<int, List<int>>? DockedHp = null,
        int? Fatigue = null, int? DaysAtSea = null,
        List<Ship.Stats>? ShipStats = null,
        Dictionary<int, List<Ship.Stats>>? DockedStats = null, int? Morale = null,
        List<string>? ShipNames = null, Dictionary<int, List<string>>? DockedNames = null,
        List<Support.Local.Models.Player.MateInfo>? MateBook = null,
        string? Explored = null, string? Spouse = null, List<string>? Heirs = null,
        int? SpouseId = null, Dictionary<int, int>? Liking = null,
        string? Name = null, string? Family = null, string? Given = null,
        Dictionary<string, int>? Tongues = null,
        int? Face = null, int? Fortune = null,
        Dictionary<int, int>? Hostility = null, List<int>? OpenedGates = null,
        List<int>? TalksLost = null, Dictionary<string, int>? Closeness = null,
        List<int>? KnownCities = null, int? Ailments = null,
        int? Formation = null, List<int>? CrewShares = null, int? HomePort = null,
        double? SeaX = null, double? SeaY = null, int? Condition = null,
        List<int>? Abilities = null, int? JobIndex = null, int? Age = null,
        int? BirthMonth = null, int? BirthDay = null, int? Blood = null, int? Nation = null,
        List<Support.Local.Models.Player.Cargo>? Cargo = null,
        Dictionary<int, List<int>>? TradeStock = null,
        List<int>? OpenedHints = null,
        List<int>? ScriptOpened = null, List<int>? ScriptClosed = null,
        List<int>? ActiveGoods = null,
        List<Support.Local.Models.Player.Betrayal>? Betrayals = null,
        Dictionary<string, DateTime>? Sulks = null,
        List<Support.Local.Models.Player.Child>? Children = null,
        string? ActiveStoryBook = null, DateTime? StoryQuestDeadline = null,
        Dictionary<string, int>? StoryProgress = null, List<string>? ClosedStoryArcs = null,
        Dictionary<int, int>? CityRates = null, int? RatesMonth = null,
        Dictionary<int, int>? CityStates = null, int? HistoryMonth = null,
        Dictionary<int, int>? HistoryNations = null, List<int>? HistoryDone = null,
        Dictionary<int, int>? AnnouncedYears = null, int? NobleRank = null,
        Dictionary<int, long>? Investments = null,
        Dictionary<int, DateTime>? AnnouncedOn = null, Dictionary<int, DateTime>? FoundOn = null, Dictionary<int, int>? CityScales = null,
        List<Support.Local.Models.Player.Rumor>? Rumors = null,
        List<Support.Local.Models.Player.Rumor>? PersonLines = null,
        Dictionary<int, int>? CityBuildings = null, Dictionary<int, int>? NationStatus = null,
        List<int>? GiftedBarmaids = null, List<int>? RefusedBarmaids = null,
        List<int>? MetBarmaids = null, List<int>? MetSponsors = null,
        int? Laps = null, Dictionary<string, int>? Purses = null,
        List<int>? Hidden = null,
        List<int>? KeptEvidence = null,
        List<Player.Trace>? Traces = null,
        Dictionary<int, string>? NamedDiscoveries = null,
        Dictionary<int, bool>? ScriptedCities = null,
        List<int>? LastSupply = null,
        int? FleetCity = null, bool? SkipsCumulative = null, bool? Suspended = null,
        Dictionary<int, string>? Scooped = null, int? Drinking = null,
        Dictionary<int, DateTime>? ScoopedOn = null,
        List<int>? VisitedCities = null,
        Dictionary<int, int>? CityVisits = null, int? LastCity = null,
        List<int>? Executed = null,
        List<string>? HireUnlocked = null,
        List<int>? MateIds = null,
        Dictionary<string, Player.PatronDock>? PatronDocks = null,
        Dictionary<int, string>? FoundBy = null, Dictionary<int, string>? AnnouncedBy = null,
        List<int>? GoneBarmaids = null,
        int? Infamy = null, int? AgingYear = null, List<int>? AgingSteps = null,
        List<int>? Settled = null, List<int>? Unresolved = null,
        DateTime? AccOpened = null, Dictionary<int, int>? AccLate = null,
        List<Player.Recall>? Recalls = null,
        int? DayTicks = null, int? Heading = null, List<int>? Wind = null,
        double? AshoreX = null, double? AshoreY = null, int? MooredHeading = null,
        Dictionary<int, int>? AccPlayed = null, string? GameId = null,
        Dictionary<int, int>? PlagueSpread = null, bool? Hardcore = null,
        List<string>? HardcoreMarks = null, string? HardcoreSeal = null,
        Dictionary<int, long>? GrowthFunds = null, Dictionary<int, int>? GoodsRates = null,
        int? StoreExpansions = null, int? StoreQuestCleared = null, bool? StoreQuestTaken = null,
        List<string>? DevMarks = null, string? DevSeal = null,
        string? Pack = null, string? PackPrint = null,
        List<string?>? AccSeats = null,
        List<Player.Conquest>? Conquests = null,
        Dictionary<int, int>? GoodsSold = null,
        int? CityInfoTipMonth = null, List<int>? HeardCities = null)
    {
        /// <summary>읽을 때 봉인을 대 본 결과 — 맞으면 참, 안 맞거나 없으면 거짓, 따지지 않는 앞 판이면 null. 파일에는 안 적는다.</summary>
        [JsonIgnore] public bool? SealOk { get; init; }
    }

    /// <summary>
    /// 세이브에 적는 계약. <see cref="Support.Local.Models.Contract"/> 를 그대로 적을 수도
    /// 있지만, 세이브 형식은 게임 쪽 모델이 바뀌어도 그대로여야 하므로 따로 둔다.
    /// </summary>
    /// <param name="Found">이 계약을 맺은 뒤 발견한 것(발견물 번호).</param>
    /// <param name="Inspector">딸려 온 감찰관 이름. 판 21 앞의 세이브에는 없다.</param>
    public sealed record Deal(
        int Hint, string Sponsor, string City, int Amount, DateTime SignedOn, int Years,
        List<int>? Found = null, string Inspector = "", bool ShipsLent = false,
        bool LoanAnnounced = false, bool BribeOpen = true, List<Contract.Clue>? Clues = null);

    /// <summary>지금 상태를 적는다. 실패하면 까닭을 돌려준다(성공이면 빈 문자열).</summary>
    /// <param name="suspended">
    /// 중단저장인지 — 원본은 중단이면 <c>SAVEDATA.TMP</c> 로 적고, 그것을 불러온 판에 「아직 저장 안 됨」
    /// 비트(<c>0x005A4D18 &amp; 0x80</c>)를 세운다(<c>0x00478E2B</c>). 우리도 <see cref="SuspendPath"/> 에 적고,
    /// 불러올 때 이 칸을 보고 그 비트를 세운다.
    /// </param>
    /// <param name="path">
    /// 적을 자리. 안 주면 <see cref="Path"/> 다 — <b>자동저장</b>만 <see cref="AutoPath"/> 를 준다.
    /// </param>
    /// <param name="slot">
    /// 고른 칸(1부터, 모드 「세이브 칸 고르기」). 주면 돌려 쓰는 칸 대신 그 칸에 적는다 — <see cref="Path"/> 에도 함께 적는다.
    /// </param>
    public static string Save(Player player, bool suspended = false, string? path = null, int slot = 0)
    {
        // 하드코어 판이면 지금 켜 둔 모드를 적어 두고 봉인한다(HardcoreRules) — 끈 뒤에 적어도 한 번 켠 것은 남는다.
        HardcoreRules.Note(player);
        var data = new Data(DevSealFrom, DateTime.Now, player.Gold, player.Date,
                            player.CityId, player.CityName,
                            new Dictionary<string, int>(player.Skills), [.. player.Hints],
                            [.. player.Mates], [.. player.Met], [.. player.Items],
                            [.. player.Supplies], [.. player.Discoveries], DealOf(player),
                            player.Crew, [.. player.Announced], player.Fame,
                            [.. player.Stored], player.Savings,
                            // 선체 칸에는 <b>선체 id</b>(Hull.Ident — 「caravel」 · 「vasa」)를 적는다 — 이름을 바꿔도 세이브가 안 깨진다.
                            // 배 이름은 아래 ShipNames 에 따로 든다. 예전 세이브의 선체 이름도 Hull.Find 가 받는다.
                            [.. player.Ships.Select(s => s.Hull.Ident)], player.Flagship,
                            player.Docked.ToDictionary(
                                e => e.Key, e => e.Value.Select(s => s.Hull.Ident).ToList()),
                            [.. player.Ships.Select(s => s.Hp)],
                            player.Docked.ToDictionary(
                                e => e.Key, e => e.Value.Select(s => s.Hp).ToList()),
                            player.Fatigue, player.DaysAtSea,
                            [.. player.Ships.Select(s => s.Snapshot())],
                            player.Docked.ToDictionary(
                                e => e.Key, e => e.Value.Select(s => s.Snapshot()).ToList()),
                            player.Morale,
                            [.. player.Ships.Select(s => s.Name)],
                            player.Docked.ToDictionary(
                                e => e.Key, e => e.Value.Select(s => s.Name).ToList()),
                            [.. player.MateBook],
                            player.Explored.ToText(),
                            player.Spouse, [.. player.Heirs],
                            player.SpouseId,
                            player.Liking.ToDictionary(p => p.Key, p => p.Value),
                            player.Name, player.Family, player.Given,
                            new Dictionary<string, int>(player.Tongues),
                            player.Face, player.Fortune,
                            player.Hostility.ToDictionary(e => e.Key, e => e.Value),
                            [.. player.OpenedGates], [.. player.TalksLost],
                            player.Closeness.ToDictionary(e => e.Key, e => e.Value),
                            [.. player.KnownCities], (int)player.Ailments,
                            player.Formation, [.. player.CrewShares], player.HomePort,
                            // 바다에서 적을 때만 배 자리를 적는다 — 도시면 도시 앞바다로 연다.
                            // 바다에서 적었거나, 뭍으로 걸어 든 도시에서 적었으면(대 둔 배 자리) 적는다.
                            player.CityId < 0 || player.Ashore != null ? player.SeaCell?.X : null,
                            player.CityId < 0 || player.Ashore != null ? player.SeaCell?.Y : null,
                            player.Condition,
                            // 능력치와 신상. 이 칸들이 없어 <b>불러오면 능력이 죄다 50</b> 이었다.
                            [.. player.Abilities], player.JobIndex, player.Age,
                            player.BirthMonth, player.BirthDay, player.Blood, player.Nation,
                            Cargo: [.. player.CargoHold],
                            TradeStock: player.TradeStock.ToDictionary(e => e.Key, e => e.Value.ToList()),
                            OpenedHints: [.. player.OpenedHints],
                            // 대본이 연 · 닫은 발견물(원본에 없는 칸).
                            ScriptOpened: [.. player.ScriptOpenedDiscoveries],
                            ScriptClosed: [.. player.ScriptClosedDiscoveries],
                            // 발견으로 판매가 켜진 교역품. 이 칸 앞의 세이브는 불러올 때 발견물 대본에서 다시 찾는다.
                            ActiveGoods: [.. player.ActiveGoods],
                            // 감찰관을 처벌해 배신한 후원자와, 기분이 상한 후원자.
                            Betrayals: [.. player.Betrayals],
                            Sulks: player.Sulks.ToDictionary(e => e.Key, e => e.Value),
                            // 아이 — 성별·태어나는 날·능력치·기능·언어. 이 칸 앞의 세이브는 이름(Heirs)만 있다.
                            Children: [.. player.Children],
                            // 초심자 개인 퀘스트라인(이야기0/1) — 묶인 책과 STORY 의뢰 기한, 장마다의 진행도·닫힘.
                            ActiveStoryBook: player.ActiveStoryBook,
                            StoryQuestDeadline: player.StoryQuestDeadline,
                            StoryProgress: player.StoryProgress.ToDictionary(e => e.Key, e => e.Value),
                            ClosedStoryArcs: [.. player.ClosedStoryArcs],
                            // 도시 시세·상태와 역사 대본 진행. 이 칸 앞의 세이브는 시세 100 · 역사를 1480년부터 되짚는다.
                            CityRates: player.CityRates.ToDictionary(e => e.Key, e => e.Value),
                            RatesMonth: player.RatesMonth,
                            CityStates: player.CityStates.ToDictionary(e => e.Key, e => e.Value),
                            HistoryMonth: player.HistoryMonth,
                            HistoryNations: player.HistoryNations.ToDictionary(e => e.Key, e => e.Value),
                            HistoryDone: [.. player.HistoryDone],
                            // 발표한 해 — 향신료·신대륙 기호품 값이 여기서부터 햇수를 센다.
                            AnnouncedYears: player.AnnouncedOn.ToDictionary(e => e.Key, e => e.Value.Year),
                            // 작위(모드 「작위」). 이 칸 앞의 세이브는 작위가 없다.
                            NobleRank: player.NobleRank,
                            // 보관함을 넓힌 횟수(모드 「작위」). 이 칸 앞의 세이브는 99칸이다.
                            StoreExpansions: player.StoreExpansions,
                            StoreQuestCleared: player.StoreQuestCleared,
                            StoreQuestTaken: player.StoreQuestTaken,
                            // 교역소 투자(모드 「작위」). 이 칸 앞의 세이브는 투자가 없다.
                            Investments: player.Investments.ToDictionary(e => e.Key, e => e.Value),
                            // 연표가 쓰는 날짜. 이 칸 앞의 세이브는 해만 있어 1월로 연다.
                            AnnouncedOn: player.AnnouncedOn.ToDictionary(e => e.Key, e => e.Value),
                            FoundOn: player.FoundOn.ToDictionary(e => e.Key, e => e.Value),
                            CityScales: player.CityScales.ToDictionary(e => e.Key, e => e.Value),
                            Rumors: [.. player.Rumors],
                            PersonLines: [.. player.PersonLines],
                            CityBuildings: player.CityBuildings.ToDictionary(e => e.Key, e => e.Value),
                            NationStatus: player.NationStatus.ToDictionary(e => e.Key, e => e.Value),
                            // 여급 형편 — 선물을 받아 봤는지, 퇴짜를 놓았는지.
                            GiftedBarmaids: [.. player.GiftedBarmaids],
                            RefusedBarmaids: [.. player.RefusedBarmaids],
                            // 낯을 튼 여급. 이 칸 앞의 세이브는 친밀도가 0 보다 큰 여급을 아는 사이로 연다.
                            MetBarmaids: [.. player.MetBarmaids],
                            // 만난 후원자 번호. 이 칸 앞의 세이브는 Met 의 이름에서 옮긴다(SponsorTable.MetFromNames).
                            MetSponsors: [.. player.MetSponsors],
                            // 지구를 몇 바퀴 돌았는지. 이 칸 앞의 세이브는 0 바퀴로 연다.
                            Laps: player.Laps,
                            // 후원자 지갑. 이 칸 앞의 세이브는 재력 가득으로 연다.
                            Purses: player.Purses.ToDictionary(e => e.Key, e => e.Value),
                            // 감찰관을 매수해 숨겨 둔 발견물.
                            Hidden: [.. player.HiddenDiscoveries],
                            // 숨겼다가 증거품을 이미 받은 발견물 — 나중에 발표 · 보고해도 물건을 또 안 준다.
                            KeptEvidence: [.. player.KeptEvidence],
                            // 누적 캐릭터가 먼저 세상에 알려 버린 발견물(발견물 칸 2).
                            Scooped: player.Scooped.ToDictionary(e => e.Key, e => e.Value),
                            // 남이 발표한 연월(칸 2). 이 칸 앞의 세이브는 그 줄이 연표에 안 선다.
                            ScoopedOn: player.ScoopedDates.ToDictionary(e => e.Key, e => e.Value),
                            // 주량 — 세대교체로만 바뀐다. 이 칸 앞의 세이브는 0 으로 연다.
                            Drinking: player.Drinking,
                            Traces: [.. player.Traces],
                            NamedDiscoveries: player.NamedDiscoveries.ToDictionary(e => e.Key, e => e.Value),
                            // 발견 대본이 세우고 없앤 도시. 이 칸 앞의 세이브는 날짜로만 센다.
                            ScriptedCities: player.ScriptedCities.ToDictionary(e => e.Key, e => e.Value),
                            // 보급 창 「전회분」. 이 칸 앞의 세이브는 0 으로 연다.
                            LastSupply: [.. player.LastSupply],
                            // 들어가 본 도시(「도시좌표」가 고르는 것). 이 칸 앞의 세이브는 지금 도시만 든다.
                            VisitedCities: [.. player.VisitedCities],
                            // 도시마다 들어간 횟수와 마지막 도시(네비게이션). 이 칸 앞의 세이브는 빈 채로 연다.
                            CityVisits: player.CityVisits.ToDictionary(e => e.Key, e => e.Value),
                            LastCity: player.LastCity >= 0 ? player.LastCity : null,
                            // 함대가 닻을 내린 도시. 이 칸 앞의 세이브는 모름으로 연다.
                            FleetCity: player.FleetCity == Player.FleetUnknown ? null : player.FleetCity,
                            // 「누적캐릭터를 등장시키지 않는다」 깃발. 이 칸 앞의 세이브는 서지 않은 것으로 연다.
                            SkipsCumulative: player.SkipsCumulative ? true : null,
                            Suspended: suspended ? true : null,
                            // 처형한 인물. 이 칸 앞의 세이브는 아무도 안 죽인 것으로 연다.
                            Executed: [.. player.Executed],
                            // 대본이 고용 가능으로 바꾼 인물. 이 칸 앞의 세이브는 아무도 안 바꾼 것으로 연다.
                            HireUnlocked: player.HireUnlocked.Count > 0 ? [.. player.HireUnlocked] : null,
                            // 부하 자리의 인물 번호. 이 칸 앞의 세이브는 불러올 때 이름으로 한 번 채운다.
                            MateIds: [.. player.MateIds],
                            // 후원자 배 칸. 이 칸 앞의 세이브는 날짜로만 셈한다(빌려준 배가 칸에 도로 찬 것으로 연다).
                            PatronDocks: player.PatronDocks.ToDictionary(e => e.Key, e => e.Value),
                            // 찾은 사람·보고한 사람 이름(발견물 칸 0·2). 이 칸 앞의 세이브는 지금 제독 이름으로 본다.
                            FoundBy: player.FoundBy.ToDictionary(e => e.Key, e => e.Value),
                            AnnouncedBy: player.AnnouncedBy.ToDictionary(e => e.Key, e => e.Value),
                            // 마을을 떠난 여급(세대교체한 옛 아내). 이 칸 앞의 세이브는 아무도 안 떠난 것으로 연다.
                            GoneBarmaids: [.. player.GoneBarmaids],
                            // 악명 — 원본은 명성과 나란히 적는다(0x00480060 이 +0xAC · +0xB0 을 적는다). 이 칸 앞의 세이브는 0 으로 연다.
                            Infamy: player.Infamy,
                            // 늙음(제독 +0x304 · +0x2EC). 이 칸 앞의 세이브는 NEW GAME 처럼 0 으로 연다.
                            AgingYear: player.AgingYear, AgingSteps: [.. player.AgingSteps],
                            // 자리 사건을 매듭지은 발견물(깃발 0x0100). 이 칸 앞의 세이브는 찾은 것으로 채운다.
                            Settled: [.. player.Settled],
                            // 모조품을 들켜 도장만 찍힌 발견물. 이 칸 앞의 세이브는 없는 것으로 연다.
                            Unresolved: [.. player.Unresolved],
                            // 누적 캐릭터를 앉힌 날과 사람마다 늦어짐 — 원본은 인물 276~280 레코드째로 적는다
                            // (0x00431E90). 이 칸 앞의 세이브는 등장시키지 않은 판으로 연다.
                            AccOpened: player.AccOpened,
                            AccLate: player.AccLate.Count > 0 ? player.AccLate.ToDictionary(e => e.Key, e => e.Value) : null,
                            // 해전 뒤 수도로 돌려보낸 사람(0x00432400). 이 칸 앞의 세이브는 아무도 안 돌려보낸 것으로 연다.
                            Recalls: player.Recalls.Count > 0 ? [.. player.Recalls] : null,
                            // 하루 안의 눈금(머리 +0x14 = 0x005A4D2C). 이 칸 앞의 세이브는 0 눈금으로 연다.
                            DayTicks: player.DayTicks,
                            // 뱃머리(제독 +0x328 = 0x005B63C8). 이 칸 앞의 세이브는 지도가 들고 있던 쪽으로 연다.
                            Heading: player.Heading,
                            // 쥐고 있던 바람(0x00586168, 0x00424E20). 이 칸 앞의 세이브는 열 때 새로 흔든다.
                            Wind: player.HeldWind is { } wind ? [.. wind] : null,
                            // 뭍에 올라 걷던 자리(제독 +0x114 · +0x310/+0x314) — 그때 SeaX/SeaY 는 대 둔 배 자리(+0x318/+0x31C)다.
                            // 뭍으로 걸어 든 도시(톨레도 같은 내륙)에서 적어도 적는다 — 이어 할 때 성문으로 나서면 그 도시 앞
                            // 뭍에 서야 한다. 예전에는 바다에서 적을 때만 적어, 도시에서 이어 하면 배 위로 돌아가 있다가
                            // 성문으로 나서면 배 곁에 내렸다. 이 칸 앞의 세이브는 대 둔 배 위에서 연다.
                            AshoreX: player.Ashore?.X,
                            AshoreY: player.Ashore?.Y,
                            MooredHeading: player.Ashore != null ? player.MooredHeading : null,
                            // 누적 캐릭터마다 튼 행적 줄 수(인물 +0x114). 이 칸 앞의 세이브는 불러온 날로 가늠한다.
                            AccPlayed: player.AccPlayed.Count > 0 ? player.AccPlayed.ToDictionary(e => e.Key, e => e.Value) : null,
                            // 이 판의 표지 — 은퇴·삭제할 때 그 판의 자동저장 칸을 가린다. 이 칸 앞의 세이브는 이름으로 가린다.
                            GameId: player.GameId.Length > 0 ? player.GameId : null,
                            // 함대가 병을 옮긴 도시와 그 달. 이 칸 앞의 세이브는 불러온 달에 옮은 것으로 친다.
                            PlagueSpread: player.PlagueSpread.ToDictionary(e => e.Key, e => e.Value),
                            // 하드코어 판 — 게임 오버가 되면 이 판의 세이브를 모두 지운다. 이 칸 앞의 세이브는 여느 판이다.
                            Hardcore: player.Hardcore ? true : null,
                            // 하드코어 판이 한 번이라도 켠 · 줄인 모드와 그 봉인 — 손으로 고치면 불러올 때 「변조」가 붙는다.
                            HardcoreMarks: player.Hardcore ? HardcoreRules.Sorted(player.HardcoreMarks) : null,
                            HardcoreSeal: player.Hardcore ? HardcoreRules.Seal(player) : null,
                            // 도시 투자 성장(모드)의 적립금. 이 칸 앞의 세이브는 적립금이 없다.
                            GrowthFunds: player.GrowthFunds.Count > 0 ? player.GrowthFunds.ToDictionary(e => e.Key, e => e.Value) : null,
                            // 교역품별 시세(모드). 이 칸 앞의 세이브는 모든 교역품이 100 이다.
                            GoodsRates: player.GoodsRates.Count > 0 ? player.GoodsRates.ToDictionary(e => e.Key, e => e.Value) : null,
                            // 개발 기능으로 고친 기록. 봉인은 글을 다 짓고 붙인다(Sealed).
                            DevMarks: player.DevMarks.Count > 0 ? HardcoreRules.Sorted(player.DevMarks) : null,
                            // 이 판을 시작한 커스텀 팩과 그 지문. 팩 없이 시작했거나 이 칸 앞의 세이브는 비어 있다.
                            Pack: player.Pack.Length > 0 ? player.Pack : null,
                            PackPrint: player.PackPrint.Length > 0 ? player.PackPrint : null,
                            // 누적 캐릭터를 앉힌 자리(표지). 이 칸 앞의 세이브는 누적캐릭터.json 차례로 채운다.
                            AccSeats: player.AccSeats is { } seats ? [.. seats] : null,
                            // 도시 공략 기록(향상된 연표). 이 칸 앞의 세이브는 행적의 공략 줄로만 센다.
                            Conquests: [.. player.Conquests],
                            // 도시마다 판 교역품 개수(모드 「교역품별 시세」). 이 칸 앞의 세이브는 하나도 안 판 것으로 연다.
                            GoodsSold: player.GoodsSold.Count > 0 ? player.GoodsSold.ToDictionary(e => e.Key, e => e.Value) : null,
                            // 부관이 「마을정보」를 귀띔한 달. 이 칸 앞의 세이브는 아직 안 한 것으로 연다.
                            CityInfoTipMonth: player.CityInfoTipMonth > 0 ? player.CityInfoTipMonth : null,
                            // 「마을정보」에서 들은 도시. 이 칸 앞의 세이브는 하나도 안 들은 것으로 연다.
                            HeardCities: player.HeardCities.Count > 0 ? [.. player.HeardCities] : null);
        try
        {
            // 중단은 제 자리(SAVEDATA.TMP)에만 적는다 — 일반 세이브와 손으로 적은 칸은 그대로 둔다(0x00479447~0x0047946F).
            bool manual = string.IsNullOrEmpty(path) && !suspended;
            string file = !string.IsNullOrEmpty(path) ? path : suspended ? SuspendPath : Path;
            var dir = System.IO.Path.GetDirectoryName(file);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string json = Sealed(data);

            // 「가장 새 것」 자리를 덮기 전에, 그 자리에 있던 것이 지난 칸에 없으면 한 칸으로 옮겨 둔다 —
            // 칸이 생기기 전에 적은 세이브나, 딴 캐릭터를 남겨 둔 채 새 캐릭터가 처음 적을 때 앞의 것이 사라지지 않게.
            if (manual && Load() is { } before
                && !Slots(ManualFiles().Concat(SlotFiles())).Any(s => s.Save.SavedAt == before.SavedAt))
            {
                try
                {
                    Directory.CreateDirectory(ManualDirectory);
                    File.Copy(Path, System.IO.Path.Combine(
                        ManualDirectory, $"SAVE_{before.SavedAt:yyyyMMdd_HHmmss_fff}.CDS"), overwrite: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }

            File.WriteAllText(file, json);

            // 손으로 적은 것이면 지난 칸으로도 한 벌 남긴다 — 다섯 칸을 넘으면 가장 오래된 것이 빠진다.
            // 칸을 못 남겨도 저장 자체는 된 것이라 까닭을 올리지 않는다.
            if (manual)
            {
                // 여느 저장은 중단저장을 지운다(0x00479119) — 남기면 지난 중단 자리로 되돌아갈 수 있다.
                // 우리는 딴 캐릭터를 남겨 둘 수 있으므로 <b>같은 판</b>의 중단저장만 지운다.
                if (Load(SuspendPath) is { } stale
                    && (string.IsNullOrEmpty(stale.GameId) || string.IsNullOrEmpty(player.GameId)
                        || stale.GameId == player.GameId))
                    DeleteSuspend();
                try
                {
                    if (slot is < 1 or > PickSlots)
                    {
                        Directory.CreateDirectory(ManualDirectory);
                        File.WriteAllText(NewManualPath(), json);
                        PruneManualSaves();
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                // 고른 칸 — 그 칸만 덮는다. 돌려 쓰는 칸에는 안 남긴다(같은 것이 두 줄로 나온다).
                // 이것은 사람이 고른 자리라 못 적으면 까닭을 올린다.
                if (slot is >= 1 and <= PickSlots)
                {
                    Directory.CreateDirectory(SlotDirectory);
                    File.WriteAllText(SlotPath(slot), json);
                }
            }
            return "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ex.Message;
        }
    }

    /// <summary>맺고 있는 계약을 적을 꼴로. 계약이 없으면 null.</summary>
    private static Deal? DealOf(Player player) =>
        player.Contract is not { } c ? null
        : new Deal(c.Hint, c.Sponsor, c.City, c.Amount, c.SignedOn, c.Years, [.. c.Found],
                   c.Inspector, c.ShipsLent, c.LoanAnnounced, c.BribeOpen, [.. c.Clues]);

    /// <summary>적어 둔 계약을 게임 쪽 모델로. 없으면 null.</summary>
    public static Contract? ContractOf(Data saved)
    {
        if (saved.Contract is not { } d) return null;

        var contract = new Contract(d.Hint, d.Sponsor, d.City, d.Amount, d.SignedOn, d.Years,
                                    d.Inspector);
        contract.Restore(d.Found);
        contract.ShipsLent = d.ShipsLent;
        contract.BribeOpen = d.BribeOpen;
        contract.LoanAnnounced = d.LoanAnnounced;
        foreach (var clue in d.Clues ?? []) contract.Note(clue);
        return contract;
    }

    /// <summary>적어 둔 것을 읽는다. 없거나 깨졌으면 null.</summary>
    /// <param name="path">읽을 자리. 안 주면 <see cref="Path"/> 다.</param>
    /// <summary>
    /// 그 세이브 파일의 소지품에 아이템 하나를 넣는다 — 개발 창 「아이템 넣기」. 실패하면 까닭, 성공이면 빈 문자열.
    /// </summary>
    /// <remarks>파일을 읽어 소지품 줄만 늘려 그대로 다시 적는다. 떠 있는 판에는 안 든다 — 그 파일을 불러와야 보인다.</remarks>
    public static string AddItem(string file, int itemId)
    {
        if (Load(file) is not { } data) return "세이브를 읽지 못했습니다.";
        try
        {
            // 개발 기능으로 고친 것이니 그 파일의 개발 기록에 남기고 다시 봉인한다.
            var next = data with
            {
                Items = [.. data.Items ?? [], itemId],
                DevMarks = HardcoreRules.Sorted([.. data.DevMarks ?? [], "dev:item"]),
            };
            File.WriteAllText(file, Sealed(next));
            return "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ex.Message;
        }
    }

    /// <summary>세이브를 글로 짓고 봉인을 붙인다 — 봉인 자리를 잡아 둔 채로 센 값을 그 자리에 넣는다.</summary>
    private static string Sealed(Data data)
    {
        string json = JsonSerializer.Serialize(data with { DevSeal = HardcoreRules.SealPlaceholder }, Pretty);
        string seal = HardcoreRules.FileSeal(json);
        int at = json.IndexOf($"\"{HardcoreRules.SealPlaceholder}\"", StringComparison.Ordinal);
        return json[..at] + $"\"{seal}\"" + json[(at + HardcoreRules.SealPlaceholder.Length + 2)..];
    }

    /// <summary>읽은 글의 봉인이 맞는지 — 봉인 자리를 도로 잡아 둔 글로 다시 센다.</summary>
    private static bool SealMatches(string text, string? seal)
    {
        if (seal is not { Length: 64 }) return false;
        int at = text.IndexOf($"\"{seal}\"", StringComparison.Ordinal);
        if (at < 0) return false;
        string bare = text[..at] + $"\"{HardcoreRules.SealPlaceholder}\"" + text[(at + seal.Length + 2)..];
        return string.Equals(HardcoreRules.FileSeal(bare), seal, StringComparison.Ordinal);
    }

    public static Data? Load(string? path = null)
    {
        string file = string.IsNullOrEmpty(path) ? Path : path;
        try
        {
            if (!File.Exists(file)) return null;
            string text = File.ReadAllText(file);
            if (JsonSerializer.Deserialize<Data>(text) is not { } data)
            {
                NoteLoadError(file, null, "빈 파일(null)");
                return null;
            }
            LoadErrors.TryRemove(System.IO.Path.GetFileName(file), out _);
            return data with { SealOk = data.Version < DevSealFrom ? null : SealMatches(text, data.DevSeal) };
        }
        catch (Exception ex)
        {
            // 어떤 까닭이든 세이브 하나를 못 읽었다고 게임이 서면 안 된다 — 다만 <b>조용히 삼키지 않는다</b>. 예전에는
            // IO · JSON 오류만 null 로 넘겨 목록에서 그 칸이 말없이 빠졌고, 「로딩이 아예 안 된다」(버그 리포트 #26)에
            // 남은 것이 없었다. 까닭을 적어 두어 목록 · 불러오기 알림과 버그 리포트 컨텍스트(Census)에 싣는다.
            // JSON 오류 글은 길다 — 어느 칸 · 몇째 줄에서 깨졌는지만 남긴다(알림 창 한 줄에 들게).
            NoteLoadError(file, ex, ex is JsonException json
                ? $"JsonException {json.Path} (줄 {(json.LineNumber is { } line ? line + 1 : 0)})"
                : $"{ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 못 읽은 세이브 — 파일 이름 → 까닭. 다시 읽혀 성공하면 빠진다. 경로는 안 적는다(버그 리포트로 나간다).
    /// </summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> LoadErrors =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>통계에 한 번씩만 올린 것(파일 · 오류 갈래) — 목록을 열 때마다 같은 오류를 또 보내지 않는다.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> ReportedLoadErrors = new();

    private static void NoteLoadError(string file, Exception? ex, string why)
    {
        string name = System.IO.Path.GetFileName(file);
        if (why.Length > 240) why = why[..240] + "…";
        LoadErrors[name] = why;
        if (ex != null && ReportedLoadErrors.TryAdd($"{name}|{ex.GetType().Name}", 0))
        {
            try { Local.Helpers.PlayStats.Error(ex); } catch { /* 통계를 못 올려도 불러오기는 그대로다 */ }
        }
    }

    /// <summary>그 파일을 못 읽은 까닭. 읽혔거나 아직 안 열어 봤으면 null.</summary>
    public static string? LoadError(string? file) =>
        LoadErrors.TryGetValue(System.IO.Path.GetFileName(string.IsNullOrEmpty(file) ? Path : file), out var why) ? why : null;

    /// <summary>지금까지 못 읽은 세이브들(「파일: 까닭」). 없으면 빈 목록.</summary>
    public static List<string> LoadErrorLines() => [.. LoadErrors.Select(e => $"{e.Key}: {e.Value}").Order()];

    /// <summary>
    /// 마지막 불러오기가 어떻게 끝났는지 — 「불러옴」 · 「목록 비었음」 · 「팩 물음에서 아니오」 따위. 버그 리포트 컨텍스트에 싣는다.
    /// </summary>
    public static string LastLoadOutcome { get; set; } = "";

    /// <summary>
    /// 세이브 자리의 한 줄 요약 — 칸마다 파일 수와 읽힌 수, 중단저장 · 가장 새 세이브가 있는지, 못 읽은 까닭.
    /// 버그 리포트 컨텍스트에 싣는다(파일 이름만, 경로 없이). 「로딩이 아예 안 된다」를 다음에는 가를 수 있게 한다(버그 리포트 #26).
    /// </summary>
    public static string Census()
    {
        static (int Files, int Read) Count(IReadOnlyCollection<string> files) =>
            (files.Count, files.Count(f => Load(f) != null));
        try
        {
            var manual = Count(ManualFiles());
            var picked = Count(SlotFiles());
            var autoFiles = new List<string>();
            if (Directory.Exists(AutoDirectory)) autoFiles.AddRange(Directory.GetFiles(AutoDirectory, "*.CDS"));
            if (File.Exists(AutoPath)) autoFiles.Add(AutoPath);
            var auto = Count(autoFiles);
            string Main(string file) => !File.Exists(file) ? "없음" : Load(file) != null ? "읽힘" : "못 읽음";
            string line = $"SAVEDATA.CDS {Main(Path)} · save {manual.Read}/{manual.Files} · slot {picked.Read}/{picked.Files} · autosave {auto.Read}/{auto.Files}"
                        + $" · SAVEDATA.TMP {Main(SuspendPath)}";
            var errors = LoadErrorLines();
            if (errors.Count > 0) line += " · 못 읽은 것 " + string.Join(" | ", errors.Take(3));
            return line;
        }
        catch (Exception ex) { return $"세이브 자리를 못 셌다 — {ex.GetType().Name}: {ex.Message}"; }
    }
}
