using System.Diagnostics;
using Microsoft.AspNetCore.Http;

internal class ScopeSmoke
{
    static int Main()
    {
        Environment.SetEnvironmentVariable("CONDUIT_REQUESTLOG_FLUSH", Path.Combine(Path.GetTempPath(), Guid.NewGuid()+".tsv"));
        StartupHook.Initialize();
        using var web = new DiagnosticListener("Microsoft.AspNetCore");
        using var ef = new DiagnosticListener("Microsoft.EntityFrameworkCore");
        const string save = "Microsoft.EntityFrameworkCore.Update.SaveChangesStarting";
        if (ef.IsEnabled(save)) return 1;
        bool Open(string id)
        {
            using var a = new Activity("request").SetIdFormat(ActivityIdFormat.W3C).Start();
            var context = new DefaultHttpContext();
            context.Request.Headers["X-Phase0-Case-Id"] = id;
            web.Write("Microsoft.AspNetCore.Hosting.HttpRequestIn.Start",context);
            var enabled = ef.IsEnabled(save);
            web.Write("Microsoft.AspNetCore.Hosting.HttpRequestIn.Stop",context);
            if (ef.IsEnabled(save)) throw new Exception("Collection outlived target");
            return enabled;
        }
        if (Open("core-r4-chat-json-m0007") || Open("core-r4-responses-json-warm-m0007") ||
            Open("phase0-r4-responses-json-m0007") || !Open("core-r4-responses-json-m0007")) return 2;
        Console.WriteLine("EF diagnostics enabled only during the tagged measured Responses request.");
        return 0;
    }
}
