using System.IO;
using System.Security.Cryptography;
using System.Text;
using CdsHelper.Support.Local.Helpers;
using Vortice.D3DCompiler;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 지도 셰이더를 <b>한 번만</b> 컴파일해 두고 다시 쓴다.
/// </summary>
/// <remarks>
/// 예전에는 켤 때마다 첫 로드에서 화면 스레드가 컴파일했다. 셰이더에 바다 효과 · 고해상도 바다 따위가 붙으며
/// 5초를 넘겨 창 제목에 「(응답 없음)」이 떴다(제보). 지금은 타이틀이 떠 있는 동안 딴 스레드가 마련하고,
/// 결과는 <c>shader\map-지문.bin</c> 에 적어 다음부터는 읽기만 한다. 지문은 셰이더 글에서 나오므로 글이 바뀌면 새로 짓는다.
/// </remarks>
internal static class MapShaders
{
    /// <summary>컴파일한 셰이더 한 벌.</summary>
    public sealed record Code(byte[] Vertex, byte[] Pixel);

    private static readonly object Gate = new();
    private static Task<Code>? _task;

    /// <summary>딴 스레드에서 마련하기 시작한다. 여러 번 불러도 한 번만 돈다.</summary>
    public static Task<Code> Warm(string source)
    {
        lock (Gate) return _task ??= Task.Run(() => Read(source) ?? Build(source));
    }

    /// <summary>마련한 것을 받는다 — 아직이면 끝날 때까지 기다린다.</summary>
    public static Code Get(string source) => Warm(source).GetAwaiter().GetResult();

    /// <summary>적어 둔 것이 그래픽 장치에서 안 받아들여졌을 때 새로 짓는다.</summary>
    public static Code Rebuild(string source)
    {
        var code = Build(source);
        lock (Gate) _task = Task.FromResult(code);
        return code;
    }

    private static string Folder => UserDataFolder.Combine("shader");

    private static string PathOf(string source) =>
        Path.Combine(Folder, $"map-{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source)))[..16]}.bin");

    private static Code Build(string source)
    {
        var code = new Code(Compiler.Compile(source, "VS", "map.hlsl", "vs_4_0").ToArray(),
                            Compiler.Compile(source, "PS", "map.hlsl", "ps_4_0").ToArray());
        Write(source, code);
        return code;
    }

    /// <summary>파일 꼴 — 알맹이 SHA-256(32) · 꼭짓점 셰이더 길이(4) · 꼭짓점 셰이더 · 점 셰이더.</summary>
    private static Code? Read(string source)
    {
        try
        {
            string path = PathOf(source);
            if (!File.Exists(path)) return null;
            byte[] all = File.ReadAllBytes(path);
            if (all.Length <= 36 || !SHA256.HashData(all.AsSpan(32)).AsSpan().SequenceEqual(all.AsSpan(0, 32))) return null;
            int vertex = BitConverter.ToInt32(all, 32);
            return vertex <= 0 || 36 + vertex >= all.Length ? null : new Code(all[36..(36 + vertex)], all[(36 + vertex)..]);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[MapShaders] 못 읽음: {ex.Message}");
            return null;
        }
    }

    /// <summary>적어 두고 옛 셰이더 것은 치운다. 못 적어도 게임은 그대로 돈다 — 다음에 또 지을 뿐이다.</summary>
    private static void Write(string source, Code code)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            string path = PathOf(source), temp = $"{path}.{Environment.ProcessId}.tmp";
            byte[] body = [.. BitConverter.GetBytes(code.Vertex.Length), .. code.Vertex, .. code.Pixel];
            File.WriteAllBytes(temp, [.. SHA256.HashData(body), .. body]);
            File.Move(temp, path, overwrite: true);
            foreach (string old in Directory.GetFiles(Folder, "map-*.bin"))
                if (!string.Equals(old, path, StringComparison.OrdinalIgnoreCase)) File.Delete(old);
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MapShaders] 못 적음: {ex.Message}"); }
    }
}
