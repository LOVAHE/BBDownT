using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using BBDownT.Core;
using static BBDownT.Core.UiText;

namespace BBDownT;

internal static class BBDownTIntlLoginUtil
{
    private static string CookieTooLong => T("国际站 Cookie 过长", "The international Cookie is too long");

    public static async Task<int> RunAsync(bool importCookie)
    {
        try
        {
            if (!importCookie) AuthenticatedWebProfileStore.Configure(Program.APP_DIR);
            using var client = importCookie ? null : new IntlLoginClient();
            return await RunWithDependenciesAsync(importCookie, client,
                cookie => IntlCookieStore.SaveAsync(Program.APP_DIR, cookie), ReadHiddenCookie,
                Console.WriteLine, BBDownTLoginUtil.PrintQrCode, Task.Delay);
        }
        catch (Exception error)
        {
            Logger.LogDebug(T("国际站登录 stage=Initialize exception={0}", "Intl login stage=Initialize exception={0}"), IntlLoginClient.ExceptionCategory(error));
            Console.WriteLine(T("国际站登录初始化失败，请重试", "Couldn't start international login. Please retry"));
            return 1;
        }
    }

    internal static async Task<int> RunWithDependenciesAsync(bool importCookie, IntlLoginClient? client,
        Func<string, Task> saveCookie, Func<string?> readCookie, Action<string> write,
        Action<Uri> showQrCode, Func<TimeSpan, Task> delay, int maxPolls = 150,
        Action<string>? diagnostic = null)
    {
        diagnostic ??= message => Logger.LogDebug("{0}", message);
        var stage = importCookie ? IntlLoginStage.Import : IntlLoginStage.Generate;
        try
        {
            if (importCookie)
            {
                write(T("请输入国际站Cookie（输入隐藏，空输入取消）：", "Paste your international Cookie (input hidden; leave empty to cancel):"));
                var input = readCookie();
                if (string.IsNullOrWhiteSpace(input)) { write(T("已取消导入国际站Cookie", "International Cookie import canceled")); return 1; }
                var cookie = IntlCookieStore.Normalize(input);
                stage = IntlLoginStage.Save;
                diagnostic(T("国际站登录 stage=Save begin", "Intl login stage=Save begin"));
                await saveCookie(cookie);
                write(T("已保存国际站Cookie，-intl将自动使用", "International Cookie saved; -intl will use it automatically"));
                return 0;
            }

            if (client is null) throw new InvalidOperationException();
            write(T("获取国际站登录二维码...", "Getting the international login QR code..."));
            var qrCode = await client.GenerateAsync();
            showQrCode(qrCode.Url);
            write(T("请使用国际站APP扫描二维码并确认登录", "Scan the QR code with the Bstation app and confirm the login"));
            IntlQrPollResult? pollResult = null;
            stage = IntlLoginStage.Poll;
            var status = await BBDownTLoginUtil.WaitForQrLoginAsync(async () =>
            {
                stage = IntlLoginStage.Poll;
                pollResult = await client.PollAsync(qrCode.Ticket);
                return pollResult.Status;
            }, delay, TimeSpan.FromSeconds(2), () => write(T("扫码成功，请在国际站APP确认登录", "Scanned. Confirm the login in the Bstation app")), maxPolls);
            if (status == QrLoginStatus.Expired)
            {
                write(T("国际站二维码已过期，请重新执行loginintl", "The international QR code has expired. Run loginintl again"));
                return 1;
            }
            if (status != QrLoginStatus.Success)
            {
                write(T("国际站扫码登录超时，请重新执行loginintl", "International QR login timed out. Run loginintl again"));
                return 1;
            }
            stage = IntlLoginStage.Sync;
            var loginCookie = await client.CompleteAsync(pollResult!.GoUrl);
            stage = IntlLoginStage.Save;
            diagnostic(T("国际站登录 stage=Save begin", "Intl login stage=Save begin"));
            await saveCookie(loginCookie);
            write(T("国际站登录成功，-intl将自动使用", "Logged in to the international site; -intl will use it automatically"));
            return 0;
        }
        catch (Exception error)
        {
            // Responses and exception details may contain tickets or cookies.
            var failedStage = stage == IntlLoginStage.Sync && client is not null ? client.CurrentStage : stage;
            diagnostic(T($"国际站登录 stage={failedStage} exception={IntlLoginClient.ExceptionCategory(error)}",
                $"Intl login stage={failedStage} exception={IntlLoginClient.ExceptionCategory(error)}"));
            if (failedStage == IntlLoginStage.Import && error is ArgumentException)
            {
                write(error.Message);
                return 1;
            }
            var description = failedStage switch
            {
                IntlLoginStage.Import => T("导入 Cookie", "import the Cookie"),
                IntlLoginStage.Generate => T("生成登录二维码", "generate the login QR code"),
                IntlLoginStage.Poll => T("轮询扫码状态", "check the QR code status"),
                IntlLoginStage.Sync => T("同步登录状态", "sync the login state"),
                IntlLoginStage.Verify => T("验证登录状态", "verify the login state"),
                IntlLoginStage.Save => T("保存登录文件", "save the login file"),
                _ => T("初始化登录", "start the login")
            };
            var advice = importCookie ? T("请重试", "Please retry.") : T("请重试或手动导入 Cookie", "Retry or import the Cookie manually.");
            write(T($"国际站{description}失败，现有登录文件未被替换，{advice}",
                $"International login: couldn't {description}; the existing login file was not replaced. {advice}"));
            return 1;
        }
    }

    private static string? ReadHiddenCookie()
    {
        if (Console.IsInputRedirected) return ReadRedirectedCookie(Console.In);
        var previousControlCMode = Console.TreatControlCAsInput;
        try
        {
            Console.TreatControlCAsInput = true;
            var cookie = ReadCookieKeys(() => Console.ReadKey(intercept: true));
            Console.WriteLine();
            return cookie;
        }
        finally { Console.TreatControlCAsInput = previousControlCMode; }
    }

    internal static string? ReadCookieKeys(Func<ConsoleKeyInfo> readKey)
    {
        var input = new StringBuilder();
        while (true)
        {
            var key = readKey();
            if (key.Key == ConsoleKey.Enter) return input.ToString();
            var control = (key.Modifiers & ConsoleModifiers.Control) != 0;
            if (key.Key == ConsoleKey.Escape || (control && key.Key is ConsoleKey.C or ConsoleKey.D)) return null;
            if (control && key.Key == ConsoleKey.U) { input.Clear(); continue; }
            if (key.Key == ConsoleKey.Backspace) { if (input.Length > 0) input.Length--; continue; }
            if (!char.IsControl(key.KeyChar))
            {
                if (input.Length >= 16384) throw new ArgumentException(CookieTooLong);
                input.Append(key.KeyChar);
            }
        }
    }

    internal static string? ReadRedirectedCookie(TextReader reader)
    {
        var input = new StringBuilder();
        while (true)
        {
            var next = reader.Read();
            if (next == -1) break;
            if (next == '\n') return input.ToString().TrimEnd('\r');
            if (input.Length >= 16384) throw new ArgumentException(CookieTooLong);
            input.Append((char)next);
        }
        return input.Length == 0 ? null : input.ToString().TrimEnd('\r');
    }
}
