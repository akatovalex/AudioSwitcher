using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Windows;
using System.Windows.Shell;

namespace AudioSwitch;

internal static class DeviceJumpList
{
    private static readonly string PipeName = "AudioSwitch.Device." + GetSessionId();

    private static int GetSessionId()
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        return process.SessionId;
    }
    internal const string Switch = "--select-output";

    internal static string? Parse(string[] args) => args.Length == 2 && args[0] == Switch &&
        AudioManager.IsValidEndpointId(args[1]) ? args[1] : null;

    internal static bool Send(string id)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(5000);
            byte[] data = Encoding.UTF8.GetBytes(id);
            if (data.Length > 512) return false;
            pipe.Write(data);
            return true;
        }
        catch (Exception ex) { System.Diagnostics.Trace.TraceWarning(ex.Message); return false; }
    }

    internal static async Task ListenAsync(Action<string> receive, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(1500);
                byte[] data = new byte[513];
                int length = 0;
                while (length < data.Length)
                {
                    int n = await pipe.ReadAsync(data.AsMemory(length), timeout.Token).ConfigureAwait(false);
                    if (n == 0) break;
                    length += n;
                }
                if (length > 0 && length <= 512)
                {
                    string id = Encoding.UTF8.GetString(data, 0, length);
                    if (AudioManager.IsValidEndpointId(id)) receive(id);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceWarning(ex.Message);
                try { await Task.Delay(200, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    internal static void Apply(IEnumerable<AudioDeviceInfo> devices,bool hideProvider=false)
    {
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe) || Path.GetFileName(exe).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            var list = new JumpList { ShowFrequentCategory = false, ShowRecentCategory = false };
            foreach (var device in devices.Where(d => d.IsActive && AudioManager.IsValidEndpointId(d.Id)).Take(20))
            {
                if (device.Id.Contains('"') || device.Id.Contains('\\')) continue;
                list.JumpItems.Add(new JumpTask { Title = device.Title, Description = hideProvider?"":device.Subtitle,
                    ApplicationPath = exe, Arguments = Switch + " \"" + device.Id + "\"",
                    IconResourcePath = exe, IconResourceIndex = 0,
                    CustomCategory = Loc.Instance.IsEnglish ? "Audio outputs" : "Устройства вывода" });
            }
            JumpList.SetJumpList(Application.Current, list);
        }
        catch (Exception ex) { System.Diagnostics.Trace.TraceWarning(ex.Message); }
    }
}
