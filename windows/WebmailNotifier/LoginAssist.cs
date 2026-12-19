using System.Text.Json;

namespace WebmailNotifier;

/// <summary>
/// 로그인 정보 저장·자동 채움(v0.6.5, 안드로이드 앱 0.4.0 방식을 옮김).
/// - 로그인 화면에서 사용자가 직접 넣은 아이디·비밀번호를 지켜보다가, 로그인에 성공한 뒤에만(비밀번호 칸이 사라진 뒤)
///   이 PC의 윈도우 사용자 계정 기준(DPAPI)으로 암호화해 설정 파일에 둔다.
/// - 다음에 로그인 화면이 뜨면 두 칸을 채우기만 한다. 로그인 버튼·OTP(2차 인증)는 사용자가 직접 한다.
/// - OTP·인증번호 칸(이름에 otp·code·auth·인증 등)은 로그인 칸으로 보지 않으므로 읽지도 채우지도 않는다.
/// - 외부로 보내지 않는다. 웹뷰2 자체 비밀번호 저장(IsPasswordAutosaveEnabled)은 그대로 끈다.
/// </summary>
public static class LoginAssist
{
    public const int MaxIdLength = 100, MaxPwLength = 200;

    public sealed record Login(string Id, string Pw);

    /// <summary>로그인 칸 찾기: 보이는 비밀번호 칸이 딱 하나(OTP 같은 이름 제외)이고 그 앞에 보이는 아이디 칸이 있는 곳. 같은 출처 프레임까지 4단계.</summary>
    public const string FormLibJs = """
        function wnLoginForm(w, depth){
          try {
            var d = w.document;
            function vis(e){
              var r = e.getBoundingClientRect(), s = w.getComputedStyle(e);
              return r.width > 0 && r.height > 0 && s.visibility !== 'hidden' && s.display !== 'none';
            }
            var pws = d.querySelectorAll('input[type=password]'), shown = [];
            for (var i = 0; i < pws.length; i++) if (vis(pws[i])) shown.push(pws[i]);
            if (shown.length === 1) {
              var pw = shown[0];
              if (!/otp|token|code|auth|cert|pin|sms|인증/i.test((pw.name || '') + ' ' + (pw.id || ''))) {
                var ins = (pw.form || d).querySelectorAll('input'), id = null;
                for (var k = 0; k < ins.length; k++) {
                  var e = ins[k];
                  if (e === pw) break;
                  var t = (e.getAttribute('type') || 'text').toLowerCase();
                  if ((t === 'text' || t === 'email' || t === 'tel') && !e.readOnly && !e.disabled && vis(e)) id = e;
                }
                if (id) return { id: id, pw: pw, w: w, sig: w.location.pathname + '|' + (id.name || id.id || '') + '|' + (pw.name || pw.id || '') };
              }
            }
            if (depth < 4) for (var j = 0; j < w.frames.length; j++) { var r2 = wnLoginForm(w.frames[j], depth + 1); if (r2) return r2; }
          } catch (x) { }
          return null;
        }
        function wnEachWin(w, depth, fn){
          try { fn(w); if (depth < 4) for (var j = 0; j < w.frames.length; j++) wnEachWin(w.frames[j], depth + 1, fn); } catch (x) { }
        }
        """;

    /// <summary>
    /// 로그인 칸을 지켜보기 시작한다. 사용자가 칠 때마다 값을 그 화면의 sessionStorage(같은 탭·같은 출처에만 보임)에 적어 두어,
    /// 로그인 버튼을 눌러 화면이 바뀌어도 앱이 읽을 수 있게 한다. 한 번 로그인하는 동안 처음 본 로그인 칸(sig)의 값만 적는다.
    /// 값을 바꾸거나 버튼을 누르지 않는다. 결과: 'ok' | 'watching' | 'noform'
    /// </summary>
    public const string WatchJs = "(function(){" + FormLibJs + """
          var f = wnLoginForm(window, 0);
          if (!f) return 'noform';
          var d = f.id.ownerDocument;
          function tell(){
            try {
              var g = wnLoginForm(window, 0);
              if (!g || !g.pw.value) return;
              var ss = g.w.sessionStorage, old = null;
              try { old = JSON.parse(ss.getItem('__wnLogin') || 'null'); } catch (y) { }
              if (old && old.sig && old.sig !== g.sig) return;
              ss.setItem('__wnLogin', JSON.stringify({ id: String(g.id.value || ''), pw: String(g.pw.value), sig: g.sig }));
            } catch (x) { }
          }
          if (d.__wnLoginWatch) { tell(); return 'watching'; }
          d.__wnLoginWatch = true;
          var types = ['input', 'change', 'keydown', 'keyup', 'click', 'submit', 'blur'];
          for (var i = 0; i < types.length; i++) d.addEventListener(types[i], tell, true);
          tell();
          return 'ok';
        })()
        """;

    /// <summary>적어 둔 값을 꺼내고 모든 프레임에서 지운다. 없으면 null.</summary>
    public const string TakeJs = "(function(){" + FormLibJs + """
          var got = null;
          wnEachWin(window, 0, function(w){
            try { var v = w.sessionStorage.getItem('__wnLogin'); if (v && !got) got = v; w.sessionStorage.removeItem('__wnLogin'); } catch (x) { }
          });
          return got;
        })()
        """;

    /// <summary>적어 둔 값을 모든 프레임에서 지운다(저장 기능을 껐을 때 등).</summary>
    public const string ClearJs = "(function(){" + FormLibJs + """
          wnEachWin(window, 0, function(w){ try { w.sessionStorage.removeItem('__wnLogin'); } catch (x) { } });
          return 'ok';
        })()
        """;

    /// <summary>
    /// 저장해 둔 값을 로그인 칸에 채운다. 로그인 버튼은 누르지 않는다.
    /// 비밀번호 칸에 이미 글자가 있거나 아이디 칸에 다른 아이디가 있으면 건드리지 않는다.
    /// 결과: 'ok' | 'hasvalue' | 'otherid' | 'noform'
    /// </summary>
    public static string BuildFillJs(string id, string pw) =>
        "(function(id, pw){" + FormLibJs + """
          var f = wnLoginForm(window, 0);
          if (!f) return 'noform';
          if (f.pw.value) return 'hasvalue';
          if (f.id.value && f.id.value !== id) return 'otherid';
          function set(el, v){
            var p = null;
            try { p = Object.getOwnPropertyDescriptor(el.ownerDocument.defaultView.HTMLInputElement.prototype, 'value'); } catch (x) { }
            if (p && p.set) p.set.call(el, v); else el.value = v;
            var types = ['input', 'change'];
            for (var i = 0; i < types.length; i++) { try { el.dispatchEvent(new (el.ownerDocument.defaultView.Event)(types[i], { bubbles: true })); } catch (x2) { } }
          }
          if (f.id.value !== id) set(f.id, id);
          set(f.pw, pw);
          try { f.pw.focus(); } catch (x3) { }
          return 'ok';
        """ + "})(" + JsonSerializer.Serialize(id) + "," + JsonSerializer.Serialize(pw) + ")";

    /// <summary>
    /// v0.6.7: 로그인 화면의 인증 방식 고르기에서 '모바일생체인증'을 골라 둔다(웹메일 기본값은 OTP).
    /// 그 라디오 버튼을 사용자가 누른 것처럼 click() 해서 화면 스크립트(OTP 칸 숨기기 등)가 그대로 돌게 한다. 로그인 버튼은 누르지 않는다.
    /// 라디오 글자는 연결된 label, 감싼 label, 바로 뒤 글자(다음 입력칸 전까지)에서 읽는다.
    /// 결과: 'ok'(골랐음) | 'already'(이미 골라져 있음) | 'none'(생체인증 버튼 없음) | 'disabled' | 'failed' | 'noform'(로그인 화면 아님)
    /// </summary>
    public const string PickBioJs = "(function(){" + FormLibJs + """
          var f = wnLoginForm(window, 0);
          if (!f) return 'noform';
          function text(r){
            var t = [];
            try { if (r.labels) for (var i = 0; i < r.labels.length; i++) t.push(r.labels[i].textContent || ''); } catch (x) { }
            var n = r.nextSibling, k = 0;
            while (n && k < 4) {
              if (n.nodeType === 1 && (n.tagName === 'INPUT' || n.tagName === 'SELECT' || n.tagName === 'BUTTON' || (n.querySelector && n.querySelector('input,select,button')))) break;
              t.push(n.textContent || '');
              n = n.nextSibling; k++;
            }
            t.push(r.value || '', r.id || '', r.title || '');
            return t.join(' ').replace(/\s+/g, '');
          }
          function find(d){
            var rs = d.querySelectorAll('input[type=radio]');
            for (var i = 0; i < rs.length; i++) if (/생체|bio|fido/i.test(text(rs[i]))) return rs[i];
            return null;
          }
          var bio = find(f.id.ownerDocument);
          if (!bio) wnEachWin(window, 0, function(w){ try { if (!bio) bio = find(w.document); } catch (x) { } });
          if (!bio) return 'none';
          if (bio.checked) return 'already';
          if (bio.disabled) return 'disabled';
          bio.click();
          return bio.checked ? 'ok' : 'failed';
        })()
        """;

    /// <summary>
    /// v0.6.8: 로그인 화면 상태 읽기(점검 창·생체인증 진행 알림용). 아무것도 누르거나 바꾸지 않는다.
    /// 결과(JSON 문자열): form(로그인 칸 있음)·bio(checked|unchecked|none)·otp(visible|hidden|none)·radios(라디오 글자, 최대 6개)·
    /// wait(휴대폰 인증 대기 안내 글자)·fail(실패·시간 초과 안내 글자)·webmail(메일함 화면). 입력값은 읽지 않는다.
    /// </summary>
    public const string LoginStateJs = "(function(){" + FormLibJs + """
          var f = wnLoginForm(window, 0);
          function vis(e){
            try { var r = e.getBoundingClientRect(), s = e.ownerDocument.defaultView.getComputedStyle(e);
                  return r.width > 0 && r.height > 0 && s.visibility !== 'hidden' && s.display !== 'none'; } catch (x) { return false; }
          }
          function text(r){
            var t = [];
            try { if (r.labels) for (var i = 0; i < r.labels.length; i++) t.push(r.labels[i].textContent || ''); } catch (x) { }
            var n = r.nextSibling, k = 0;
            while (n && k < 4) {
              if (n.nodeType === 1 && (n.tagName === 'INPUT' || n.tagName === 'SELECT' || n.tagName === 'BUTTON' || (n.querySelector && n.querySelector('input,select,button')))) break;
              t.push(n.textContent || '');
              n = n.nextSibling; k++;
            }
            if (!t.join('').trim()) t.push(r.value || '', r.id || '');
            return t.join(' ').replace(/\s+/g, ' ').trim().substring(0, 20);
          }
          var radios = [], bio = 'none', otp = 'none', all = '';
          wnEachWin(window, 0, function(w){
            var d = w.document;
            var rs = d.querySelectorAll('input[type=radio]');
            for (var i = 0; i < rs.length; i++) {
              var tx = text(rs[i]);
              if (radios.length < 6) radios.push((rs[i].checked ? '◉' : '○') + tx);
              if (bio === 'none' && /생체|bio|fido/i.test(tx + ' ' + (rs[i].value || '') + ' ' + (rs[i].id || ''))) bio = rs[i].checked ? 'checked' : 'unchecked';
            }
            var ins = d.querySelectorAll('input');
            for (var j = 0; j < ins.length; j++) {
              var e = ins[j], ty = (e.getAttribute('type') || 'text').toLowerCase();
              if (ty === 'radio' || ty === 'checkbox' || ty === 'hidden') continue;
              if (/otp/i.test((e.name || '') + ' ' + (e.id || ''))) { var v = vis(e) ? 'visible' : 'hidden'; if (otp !== 'visible') otp = v; }
            }
            try { if (d.body) all += ' ' + (d.body.innerText || '').substring(0, 4000); } catch (x) { }
          });
          all = all.replace(/\s+/g, ' ');
          function snip(re){ var m = re.exec(all); if (!m) return ''; var a = Math.max(0, m.index - 15); return all.substring(a, Math.min(all.length, m.index + m[0].length + 25)).trim(); }
          var wait = snip(/(휴대폰|휴대전화|모바일|스마트폰|앱|단말).{0,25}(인증|승인).{0,20}(요청|진행|대기|해\s*주|하여\s*주|하십시오|하세요|해주세요|바랍니다)|인증\s*(대기|요청\s*중|진행\s*중|을\s*기다리)|남은\s*시간/);
          var fail = snip(/(인증|승인).{0,15}(시간.{0,4}초과|만료|실패|거부|거절|취소)|시간이\s*초과|유효\s*시간.{0,10}(지났|만료)/);
          var webmail = /(받은|보낸)\s*(메일|편지)함/.test(all);
          return JSON.stringify({ form: !!f, bio: bio, otp: otp, radios: radios, wait: wait, fail: fail, webmail: webmail });
        })()
        """;

    public sealed record LoginState(bool Form, string Bio, string Otp, IReadOnlyList<string> Radios, string Wait, string Fail, bool Webmail);

    /// <summary>LoginStateJs 결과를 읽는다. 실패하면 null.</summary>
    public static LoginState? ParseState(string? scriptResult)
    {
        var json = JsString(scriptResult);
        if (json is null) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            string S(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            var radios = r.TryGetProperty("radios", out var ra) && ra.ValueKind == JsonValueKind.Array
                ? ra.EnumerateArray().Select(x => x.GetString() ?? "").ToList() : new List<string>();
            return new LoginState(r.TryGetProperty("form", out var f) && f.ValueKind == JsonValueKind.True,
                S("bio") is { Length: > 0 } b ? b : "none", S("otp") is { Length: > 0 } o ? o : "none", radios,
                S("wait"), S("fail"), r.TryGetProperty("webmail", out var w) && w.ValueKind == JsonValueKind.True);
        }
        catch { return null; }
    }

    /// <summary>ExecuteScriptAsync 결과(JSON 값)를 문자열로. null·오류면 null.</summary>
    public static string? JsString(string? r)
    {
        if (string.IsNullOrEmpty(r) || r == "null") return null;
        try { return JsonSerializer.Deserialize<string>(r); } catch { return null; }
    }

    /// <summary>TakeJs 결과를 아이디·비밀번호로. 비었거나 이상하면 null.</summary>
    public static Login? ParseTaken(string? scriptResult)
    {
        var json = JsString(scriptResult);
        if (json is null) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var id = root.TryGetProperty("id", out var i) ? i.GetString() ?? "" : "";
            var pw = root.TryGetProperty("pw", out var p) ? p.GetString() ?? "" : "";
            id = id.Trim();
            if (id.Length == 0 || pw.Length == 0 || id.Length > MaxIdLength || pw.Length > MaxPwLength) return null;
            return new Login(id, pw);
        }
        catch { return null; }
    }

    /// <summary>화면 표시용 아이디 일부("ab***").</summary>
    public static string Hint(string id) => id.Length <= 2 ? id + "***" : id[..2] + "***";

    /// <summary>암호화한 값(protect)으로 설정에 넣는다. 새로 저장했거나 바뀌었으면 true.</summary>
    public static bool Store(AppSettings s, Login l, Func<string, string> protect, Func<string, string> unprotect)
    {
        var old = Load(s, unprotect);
        if (old == l) return false;
        var blob = protect(JsonSerializer.Serialize(new { id = l.Id, pw = l.Pw }));
        if (string.IsNullOrEmpty(blob)) return false;
        s.LoginProtected = blob;
        s.LoginIdHint = Hint(l.Id);
        return true;
    }

    /// <summary>저장된 값을 푼다. 없거나 풀 수 없으면(다른 PC·계정) null.</summary>
    public static Login? Load(AppSettings s, Func<string, string> unprotect)
    {
        if (string.IsNullOrEmpty(s.LoginProtected)) return null;
        try
        {
            var json = unprotect(s.LoginProtected);
            if (string.IsNullOrEmpty(json)) return null;
            using var doc = JsonDocument.Parse(json);
            var id = doc.RootElement.GetProperty("id").GetString() ?? "";
            var pw = doc.RootElement.GetProperty("pw").GetString() ?? "";
            return id.Length == 0 || pw.Length == 0 ? null : new Login(id, pw);
        }
        catch { return null; }
    }

    public static void Clear(AppSettings s)
    {
        s.LoginProtected = "";
        s.LoginIdHint = "";
    }
}
