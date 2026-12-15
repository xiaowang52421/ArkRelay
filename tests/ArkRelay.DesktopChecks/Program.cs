using System.Diagnostics;
using System.Text.Json;
using ArkRelay.Core;
using ArkRelay.Engine;
using Microsoft.Web.WebView2.Core;

namespace ArkRelay.DesktopChecks;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        string? output = args.Length == 1 ? Path.GetFullPath(args[0]) : null;
        if (output != null) Directory.CreateDirectory(output);
        var home = Directory.CreateTempSubdirectory("ArkRelay-Desktop-");
        int failure = 0;
        int webProcess = 0;
        try
        {
            var data = new GameData(Path.Combine(AppContext.BaseDirectory, "data"));
            var files = new LocalFiles(home.FullName);
            using var form = new MainForm(files, data) { ShowInTaskbar = false, Opacity = 0 };
            form.Shown += async (_, _) =>
            {
                try
                {
                    await form.Ready.Task.WaitAsync(TimeSpan.FromSeconds(35));
                    var web = form.View.CoreWebView2;
                    webProcess = checked((int)web.BrowserProcessId);
                    await CheckWindow(web, output);
                    var saved = files.ReadProfile(data);
                    if (saved.Daily.Mode != "goal" || saved.Daily.Allowed.Single() != "1-7" ||
                        saved.Stock["30012"] != 3 || !saved.StockConfirmed || saved.Pulls.Reserve != 20 ||
                        saved.Roster.Count != 2 || saved.Goals.Count != 1 || files.ReadDevice().Platform != "pc")
                        throw new InvalidDataException("Stored profile does not match the UI.");
                    Console.WriteLine("Passed desktop checks: controls, plans, stock, forecast, navigation, layout and persistence.");
                }
                catch (Exception e)
                {
                    Console.Error.WriteLine(e);
                    failure = 1;
                }
                finally { form.Close(); }
            };
            Application.Run(form);
        }
        finally
        {
            if (webProcess != 0)
            {
                using var browser = Process.GetProcessesByName("msedgewebview2").FirstOrDefault(p => p.Id == webProcess);
                if (browser != null && !browser.WaitForExit(15000)) throw new TimeoutException("Test WebView did not close.");
            }
            home.Delete(true);
        }
        return failure;
    }

    private static async Task CheckWindow(CoreWebView2 web, string? output)
    {
        async Task<bool> Query(string expression) =>
            await web.ExecuteScriptAsync("Boolean(" + expression + ")") == "true";
        async Task Wait(string condition)
        {
            var timer = Stopwatch.StartNew();
            while (!await Query(condition))
            {
                if (timer.ElapsedMilliseconds > 5500)
                {
                    var notes = await web.ExecuteScriptAsync("""
                        ({page:document.querySelector('h1')?.textContent,
                          error:document.querySelector('.form-error')?.textContent,
                          toast:document.querySelector('#toast')?.textContent,
                          state:document.querySelector('#modal')?.open,body:document.body.innerText.slice(-300)})
                        """);
                    throw new TimeoutException(condition + "\n" + notes);
                }
                await Task.Delay(40);
            }
        }
        async Task Action(string statements, string condition)
        {
            string result = await web.ExecuteScriptAsync("(()=>{" + statements + ";return true;})()");
            if (result != "true") throw new InvalidOperationException("Action failed: " + statements);
            await Wait(condition);
        }
        async Task Click(string selector, string condition) =>
            await Action("$(" + Json.Write(selector) + ").click()", condition);
        Task Page(string name) => Click($"#rail [data-val='{name}']", $"page==='{name}' && $('#page').childElementCount");
        async Task Size(int w, int h)
        {
            _ = await web.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride", Json.Write(new
                { width = w, height = h, mobile = false, deviceScaleFactor = 1 }));
            await Wait($"innerWidth==={w} && innerHeight==={h}");
            await Task.Delay(90);
        }
        async Task Capture(string file)
        {
            await Wait("!$('#toast').classList.contains('bad') && $('#main').scrollWidth<=$('#main').clientWidth+1");
            if (output == null) return;
            await web.ExecuteScriptAsync("$('#toast').className=''");
            await Task.Delay(200);
            await using var stream = File.Create(Path.Combine(output, file + ".png"));
            await web.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
        }

        await Wait("document.querySelector('.hero')");
        await Size(1272, 720);
        await Capture("first-run");
        await Click("[data-act=toggle][data-val=base]", "!view.profile.daily.base");
        await Click("[data-act=toggle][data-val=base]", "view.profile.daily.base");
        await Page("settings");
        await Wait("!!$('[data-val=images]') && !document.body.innerText.includes('MAA') && !document.querySelector('[data-act=install]')");
        await Capture("settings");
        await Click("[name=platform][value=adb]", "!$('#android').hidden");
        await Click("[data-act=saveDevice]", "view.device.platform==='adb'");
        await Click("[name=platform][value=pc]", "!$('#win').hidden");
        await Click("#rail [data-val=roster]", "$('#modal').open && $('#modal').innerText.includes('连接设置有未保存')");
        await Click("#modal [data-act=close].btn", "!$('#modal').open && page==='settings' && !$('#win').hidden");
        await Click("[data-act=saveDevice]", "view.device.platform==='pc'");
        await Page("roster");
        foreach (var id in new[] { "char_103_angel", "char_002_amiya" })
        {
            await Click("#head [data-act=pick]", "$('.picker')");
            await Click($"#modal [data-val='{id}']", "$('[name=elite]')");
            if (id == "char_103_angel")
                await Action("""
                    $('[name=elite]').value=1; $('[name=elite]').dispatchEvent(new Event('change'));
                    $('[name=level]').value=40; $('[name=skill]').value=4;
                    """, "$('[name=level]').max==='80'");
            await Click("[data-submit=saveRoster]", $"view.profile.roster.{id} && !$('#modal').open");
        }
        await Page("goals");
        await Click("#head [data-act=pick]", "$('.picker')");
        await Action("""
            const input=$('#modal input[type=search]');
            input.value='能天使';input.dispatchEvent(new Event('input'));
            """, "!$('#modal [data-val=char_103_angel]').hidden");
        await Click("#modal [data-val=char_103_angel]", "$('[name=elite]').value==='2'");
        await Action("""
            $('[name=level]').value=60;$('[name=level]').dispatchEvent(new Event('change'));
            $('[name=m2]').value=3; $('[name=u0]').value=1;
            """, "!$('[name=u0]').disabled");
        await Click("[data-submit=saveGoal]", "view.profile.goals.char_103_angel && view.plan.missing.length>0");
        await Click("[data-act=material]", "$('[name=item]')");
        await Action("$('[name=count]').value=12", "$('[name=item]').value==='30012'");
        await Click("[data-submit=saveMaterial]", "view.profile.materialGoals['30012']===12");
        await Capture("plan");
        await Page("stock");
        await Action("""
            const rock=$('[data-item="30012"]');rock.value=3;
            rock.dispatchEvent(new Event('input',{bubbles:true}));
            """, "$('.stock-tools .tag').textContent==='修改未保存'");
        await Click("[data-act=run][data-val=depot]", "$('#modal').open && $('#modal').innerText.includes('库存有未保存')");
        await Click("#modal [data-act=close].btn", "!$('#modal').open && page==='stock' && !view.profile.stockConfirmed");
        await Click("#rail [data-val=today]", "$('#modal').open && !view.profile.stockConfirmed");
        await Click("[data-act=leave][data-val=save]", "page==='today' && view.profile.stockConfirmed && !$('#modal').open");
        await Click("[data-act=toggle][data-val=fight]", "$('#modal').open && !$('#fixed').hidden");
        await Click("[name=mode][value=goal]", "!$('#goal').hidden");
        await Click("[name=allowed][value='1-7']", "$('#planPreview').textContent.includes('1-7')");
        await Capture("fight");
        await Click("[data-submit=saveFight]", "view.plan.next==='1-7' && !$('#modal').open");
        await Wait("$('.hero p').textContent.includes('固源岩')");
        await Capture("today");
        await Click("[data-act=project]", "$('.projection') && $('#modal').innerText.includes('1-7')");
        await Wait("view.profile.stock['30012']===3");
        await Capture("projection");
        await Click("[data-act=week]", "$('.week') && $$('.week .day').length===7");
        await Wait("$('.week .day').innerText.includes('1-7') && $('.week .day').innerText.includes('固源岩 缺') && view.profile.stock['30012']===3");
        await Capture("week");
        await Click("[data-act=project].btn:not(.link)", "$('#modal').innerText.includes('试算今日方案')");
        await Click("#modal .close", "!$('#modal').open");
        await Page("pulls");
        await Action("""
            $('[name=target]').value='char_103_angel';
            $('[name=orundum]').value=72000;
            $('[name=reserve]').value=20;
            $('[name=reserve]').dispatchEvent(new Event('input',{bubbles:true}));
            """, "$('#odds').innerText.includes('100 抽')");
        await Click("[data-act=savePulls]", "view.profile.pulls.reserve===20");
        await Wait("$('.fit').innerText.includes('速射手')");
        await Capture("pulls");
        await Action("$('[name=reserve]').value=30", "$('[name=reserve]').value==='30'");
        await Click("#rail [data-val=team]", "$('#modal').open && $('#modal').innerText.includes('寻访预算有未保存')");
        await Click("[data-act=leave][data-val=discard]", "page==='team' && !$('#modal').open");
        await Page("pulls");
        await Wait("$('[name=reserve]').value==='20'");
        await Page("team");
        await Wait("$('.capabilities').children.length===9");
        await Capture("squad");
        await Size(846, 515);
        foreach (string page in new[] { "today", "goals", "roster", "stock", "team", "pulls", "history", "settings" })
        {
            await Page(page);
            await Wait("$('#rail').scrollWidth<=$('#rail').clientWidth+1 && $('#page').scrollWidth<=$('#page').clientWidth+1");
            await Capture("small-" + page);
        }
        await Page("today");
        await Click("[data-act=fight]", "$('#modal').open");
        await Wait("$('.modal-body').scrollWidth<=$('.modal-body').clientWidth+1");
        await Click("[data-act=close]", "!$('#modal').open");
    }
}
