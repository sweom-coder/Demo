using Microsoft.Web.WebView2.Core;

namespace WebmailNotifier;

/// <summary>
/// 보이지 않는 WebView2 로 '확인할 주소'를 열어 화면 내용을 읽는다.
/// 메인 창과 같은 프로필(쿠키)을 쓰므로, 사용자가 직접 로그인한 세션을 그대로 이용한다.
/// 확인이 끝나면 about:blank 로 비워 웹메일 스크립트가 백그라운드에서 계속 돌지 않게 한다.
/// </summary>
public sealed class CheckService : IDisposable
{
    private readonly Control _host;
    private readonly CoreWebView2Environment _env;
    private CoreWebView2Controller? _controller;

    public CheckService(Control host, CoreWebView2Environment env)
    {
        _host = host;
        _env = env;
    }

    private async Task<CoreWebView2> EnsureAsync()
    {
        if (_controller is null)
        {
            _controller = await _env.CreateCoreWebView2ControllerAsync(_host.Handle);
            _controller.IsVisible = false;
            _controller.Bounds = new Rectangle(0, 0, 1280, 900);
            WebViewSetup.ApplySettings(_controller.CoreWebView2);
            // 숨은 창에서는 팝업을 열지 않는다
            _controller.CoreWebView2.NewWindowRequested += (_, e) => e.Handled = true;
        }
        return _controller.CoreWebView2;
    }

    public async Task<PageSnapshot> FetchAsync(string url, int waitSec, CancellationToken ct = default)
    {
        var core = await EnsureAsync();
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnCompleted(object? s, CoreWebView2NavigationCompletedEventArgs e) => tcs.TrySetResult(e.IsSuccess);

        core.NavigationCompleted += OnCompleted;
        try
        {
            core.Navigate(url);
            var finished = await Task.WhenAny(tcs.Task, Task.Delay(TimeSpan.FromSeconds(45), ct));
            if (finished != tcs.Task) throw new TimeoutException("웹메일 응답 시간이 초과되었습니다.");
        }
        finally
        {
            core.NavigationCompleted -= OnCompleted;
        }

        // 받은편지함 목록·숫자가 스크립트(AJAX)로 늦게 채워지는 경우를 기다린다
        await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(waitSec, 1, 30)), ct);
        var json = await core.ExecuteScriptAsync(MailAnalyzer.ExtractJs);
        return MailAnalyzer.ParseScriptResult(json);
    }

    public void Reset()
    {
        try { _controller?.CoreWebView2.Navigate("about:blank"); } catch { /* 무시 */ }
    }

    public void Dispose()
    {
        _controller?.Close();
        _controller = null;
    }
}
