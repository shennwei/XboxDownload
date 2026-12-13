using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace XboxDownload.Web;

internal static class Program
{
    private static async Task<int> Main()
    {
        try
        {
            Console.OutputEncoding = Encoding.UTF8;
        }
        catch
        {
            // some hosts do not expose a console
        }

        var configDirectory = Environment.GetEnvironmentVariable("CONFIG_DIR");
        if (string.IsNullOrWhiteSpace(configDirectory))
            configDirectory = System.IO.Path.Combine(AppContext.BaseDirectory, "config");

        var store = new ConfigStore(System.IO.Path.Combine(configDirectory, "config.json"));
        var runtime = new Runtime(store);

        runtime.Start();

        var web = new WebServer(runtime);
        var webError = web.Start();

        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
        Console.WriteLine();
        Console.WriteLine($"XboxDownload.Web {version}  (Docker / headless)");
        Console.WriteLine($"配置文件 : {store.Path}");
        Console.WriteLine($"本机 IPv4: {(runtime.DetectedIp.Length > 0 ? runtime.DetectedIp : "未检测到")}");
        Console.WriteLine($"网页配置 : http://{(runtime.DetectedIp.Length > 0 ? runtime.DetectedIp : "127.0.0.1")}:{runtime.Config.Web.Port}");
        Console.WriteLine();

        if (webError.Length > 0)
        {
            Console.Error.WriteLine(webError);
            runtime.Stop();
            return 1;
        }

        var stop = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void RequestStop() => stop.TrySetResult();

        Console.CancelKeyPress += (_, args) =>
        {
            args.Cancel = true;
            RequestStop();
        };

        using var sigterm = Register(PosixSignal.SIGTERM, RequestStop);
        using var sigint = Register(PosixSignal.SIGINT, RequestStop);

        await stop.Task;

        Console.WriteLine("正在退出...");
        web.Stop();
        runtime.Stop();
        return 0;
    }

    private static PosixSignalRegistration? Register(PosixSignal signal, Action action)
    {
        try
        {
            return PosixSignalRegistration.Create(signal, context =>
            {
                context.Cancel = true;
                action();
            });
        }
        catch
        {
            return null;
        }
    }
}
