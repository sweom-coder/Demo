using DuetApp;

int fail = 0;
void Check(string name, bool ok) { Console.WriteLine($"{(ok ? "OK  " : "FAIL")} {name}"); if (!ok) fail++; }
const string home = AppSettings.DefaultHomeUrl;

// 앱 안에서 열 주소
Check("claude.ai", LinkPolicy.IsInApp("https://claude.ai/chat/abc", home));
Check("하위 도메인", LinkPolicy.IsInApp("https://support.claude.ai/x", home));
Check("구글 로그인", LinkPolicy.IsInApp("https://accounts.google.com/o/oauth2/auth?x=1", home));
Check("anthropic", LinkPolicy.IsInApp("https://www.anthropic.com/legal", home));
Check("about:blank", LinkPolicy.IsInApp("about:blank", home));
// 기본 브라우저로 넘길 주소
Check("외부 사이트", !LinkPolicy.IsInApp("https://www.law.go.kr/", home));
Check("비슷한 이름 속임 도메인", !LinkPolicy.IsInApp("https://evilclaude.ai/", home));
Check("claude.ai.evil.com", !LinkPolicy.IsInApp("https://claude.ai.evil.com/", home));
Check("mailto", !LinkPolicy.IsInApp("mailto:a@b.c", home));
// 처음 화면을 바꾸면 그 도메인도 앱 안
Check("바꾼 처음 화면 도메인", LinkPolicy.IsInApp("https://example.org/a", "https://example.org/"));

// 주소 정리
Check("스킴 없으면 https", AppSettings.NormalizeUrl(" claude.ai/new ") == "https://claude.ai/new");
Check("http 거부", AppSettings.NormalizeUrl("http://claude.ai") == null);
Check("빈 값", AppSettings.NormalizeUrl("  ") == null);
Check("javascript 거부", AppSettings.NormalizeUrl("javascript:alert(1)") == null);

Console.WriteLine(fail == 0 ? "모두 통과" : $"{fail}건 실패");
return fail == 0 ? 0 : 1;
