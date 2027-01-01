"""
실제 알리미 창으로 하는 휴대폰 알림 시험(윈도우 전용, CI). 사용: python run.py <WMN_TEST 로 빌드한 WebmailNotifier.exe>
가짜 텔레그램 서버와 가짜 웹메일을 띄우고, 윈도우가 종료·절전 때 보내는 메시지를 창에 보내 본다.
개인 설정 폴더(%LOCALAPPDATA%\\WebmailNotifier)를 지우고 쓰므로 CI(환경변수 CI)에서만 돈다.
"""
import ctypes, ctypes.wintypes as wt, datetime, http.server, json, os, pathlib, shutil, subprocess, sys, threading, time, urllib.parse

if not os.environ.get("CI"):
    sys.exit("CI에서만 실행합니다(설정 폴더를 지우고 시작함).")
exe = str(pathlib.Path(sys.argv[1]).resolve())
DIR = pathlib.Path(os.environ["LOCALAPPDATA"]) / "WebmailNotifier"
SET = DIR / "settings.json"
received, mode, web = [], {"v": "ok"}, {"page": "mail"}
DUP = "다른 PC 또는 다른 웹브라우저에서 로그인하여 현재 접속은 강제 로그아웃 됩니다."


class H(http.server.BaseHTTPRequestHandler):
    def log_message(self, *a): pass

    def out(self, code, body, typ):
        b = body.encode()
        self.send_response(code); self.send_header("Content-Type", typ + "; charset=utf-8"); self.send_header("Content-Length", str(len(b))); self.end_headers(); self.wfile.write(b)

    def do_GET(self):
        if self.path.startswith("/state"): return self.out(200, web["page"], "text/plain")
        if web["page"] == "mail" and not self.path.startswith("/login"):
            return self.out(200, f"""<html><head><title>mail</title></head><body><div>받은메일함 3</div><div>보낸메일함</div><script>
              setInterval(async()=>{{const s=await (await fetch('/state')).text(); if(s=='dup'){{ alert({json.dumps(DUP)}); location='/login'; }} }},500)</script></body></html>""", "text/html")
        self.out(200, "<html><body>로그인 <input id=i><input type=password></body></html>", "text/html")

    def do_POST(self):
        q = urllib.parse.parse_qs(self.rfile.read(int(self.headers["Content-Length"])).decode())
        m = mode["v"]
        if m == "hang":
            time.sleep(20); return
        if m == "fail": return self.out(502, '{"ok":false,"error_code":502,"description":"Bad Gateway"}', "application/json")
        received.append((time.time(), q["text"][0]))
        self.out(200, '{"ok":true}', "application/json")


srv = http.server.ThreadingHTTPServer(("127.0.0.1", 0), H); srv.daemon_threads = True
threading.Thread(target=srv.serve_forever, daemon=True).start()
base = f"http://127.0.0.1:{srv.server_port}"

u = ctypes.windll.user32
u.SendMessageTimeoutW.argtypes = [wt.HWND, wt.UINT, ctypes.c_size_t, ctypes.c_ssize_t, wt.UINT, wt.UINT, ctypes.POINTER(ctypes.c_size_t)]
ENUM = ctypes.WINFUNCTYPE(wt.BOOL, wt.HWND, wt.LPARAM)


def windows(pid):
    res = []
    def cb(h, _):
        p = wt.DWORD(); u.GetWindowThreadProcessId(h, ctypes.byref(p))
        if p.value == pid:
            t = ctypes.create_unicode_buffer(300); u.GetWindowTextW(h, t, 300); res.append((h, t.value, bool(u.IsWindowVisible(h))))
        return True
    u.EnumWindows(ENUM(cb), 0)
    return res


def main_window(pid):
    return next((h for h, t, _ in windows(pid) if "업무메일 알리미 v" in t), None)


def send(h, msg, w, l=0):
    r = ctypes.c_size_t(); t = time.time()
    ok = u.SendMessageTimeoutW(h, msg, w, l, 0, 15000, ctypes.byref(r))
    return bool(ok), r.value, time.time() - t


def protect(text):
    ps = "Add-Type -AssemblyName System.Security; [Convert]::ToBase64String([Security.Cryptography.ProtectedData]::Protect([Text.Encoding]::UTF8.GetBytes('%s'),[Text.Encoding]::UTF8.GetBytes('WebmailNotifier.v1'),'CurrentUser'))" % text
    return subprocess.run(["powershell", "-NoProfile", "-Command", ps], capture_output=True, text=True, check=True).stdout.strip()


TOKEN = protect("1:test")
VER = None


def settings(**kw):
    s = dict(HomeUrl=base + "/", CountRegex=r"받은메일함\s*(\d+)", RefreshFramePath="9", IntervalMin=1, TelegramEnabled=True, TelegramTokenProtected=TOKEN,
             TelegramChatId="1", AutoStartAsked=True, FoldersPicked=True, Folders=[], AppVersion=VER or "")
    s.update(kw)
    DIR.mkdir(parents=True, exist_ok=True)
    SET.write_text(json.dumps(s, ensure_ascii=False), encoding="utf-8")


def read(): return json.loads(SET.read_text(encoding="utf-8-sig"))


def start(*args):
    p = subprocess.Popen([exe, *args], env={**os.environ, "WMN_TEST_API": base + "/bot"})
    for _ in range(60):
        time.sleep(0.5)
        h = main_window(p.pid)
        if h and (DIR / "WebView2").exists(): break
    else: raise SystemExit("창이 뜨지 않음: " + str(windows(p.pid)))
    time.sleep(6)
    return p, h


def wait_for(pred, sec):
    end = time.time() + sec
    while time.time() < end:
        if any(pred(t) for _, t in received): return True
        time.sleep(0.3)
    return False


def stop(p):
    if p.poll() is None: subprocess.run(["taskkill", "/F", "/T", "/PID", str(p.pid)], capture_output=True)
    time.sleep(2)


fails = 0


def check(name, ok, detail=""):
    global fails
    fails += not ok
    print(("OK   " if ok else "FAIL ") + name + ("" if ok else f"  {detail}"), flush=True)


QUERYEND, END, POWER, CLOSE = 0x11, 0x16, 0x218, 0x10
shutil.rmtree(DIR, ignore_errors=True)

# 1) 처음 실행: 자동 실행을 묻는다
settings(AutoStartAsked=False, TelegramEnabled=False)
p, h = start()
VER = read()["AppVersion"]
ask = [t for _, t, v in windows(p.pid) if t == "자동 실행" and v]
check("첫 실행 때 자동 실행을 묻는다", bool(ask), windows(p.pid))
stop(p)

# 2) 지난번에 알리지 못하고 꺼졌다가 켜짐 + 서버 장애 → 보관했다가 다시 보냄 → 중복 로그인 까닭
ago = (datetime.datetime.now() - datetime.timedelta(hours=2)).isoformat()
settings(OffUntold=True, LastAliveAt=ago)
mode["v"] = "fail"
p, h = start()
check("전송 실패하면 보관", len(read().get("PhonePending", [])) == 1 and not received, read().get("PhonePending"))
mode["v"] = "ok"
check("연결되면 다시 보냄(꺼졌다가 켜짐 알림)", wait_for(lambda t: "다시 켜졌습니다" in t, 75), received)
time.sleep(1)
check("보낸 뒤 보관함 비움", read()["PhonePending"] == [])
for _ in range(90):   # 로그인된 상태로 한 번 정상 확인될 때까지
    if "안읽은 메일 3통" in read().get("LastStatus", ""): break
    time.sleep(1)
check("가짜 웹메일을 정상으로 읽음", "안읽은 메일 3통" in read().get("LastStatus", ""), read().get("LastStatus"))
u.ShowWindow(h, 6)   # 최소화: 안내창이 자동으로 닫힘
web["page"] = "dup"
check("로그인 끊김 알림에 중복 로그인 까닭", wait_for(lambda t: "로그인이 필요합니다" in t and "다른 PC나 브라우저" in t, 130), received[-3:])
check("로그인 끊김 알림은 한 번", sum("로그인이 필요합니다" in t for _, t in received) == 1, received)

# 3) 절전: 들어갈 때 알림, 응답이 없어도 2초 안에 돌아옴
received.clear()
ok, _, sec = send(h, POWER, 4)
check("절전 직전에 알림", ok and wait_for(lambda t: "절전에 들어갑니다" in t, 1), received)
check(f"절전 처리 2초 안({sec:.2f}초)", sec < 2)
send(h, POWER, 18); time.sleep(0.2); send(h, POWER, 4)
check("저절로 잠깐 깼다 다시 잘 때는 안 알림", sum("절전" in t for _, t in received) == 1, received)
send(h, POWER, 18); send(h, POWER, 7)
mode["v"] = "hang"
ok, _, sec = send(h, POWER, 4)
check(f"서버가 응답하지 않아도 절전을 2초 넘게 막지 않음({sec:.2f}초)", ok and sec < 2)
send(h, POWER, 18); send(h, POWER, 7)

# 4) 종료가 취소되면 계속 돌아야 한다
mode["v"] = "ok"; received.clear()
ok, r, _ = send(h, QUERYEND, 0)
check("윈도우 종료를 막지 않음", ok and r == 1, r)
send(h, END, 0)
before = read()["LastCheckAt"]
time.sleep(70)
check("종료가 취소되면 꺼짐 알림을 안 보냄", p.poll() is None and not any("꺼집니다" in t for _, t in received), received)
check("종료가 취소된 뒤에도 확인을 계속함", read()["LastCheckAt"] != before, before)

# 5) 윈도우 종료
send(h, QUERYEND, 0)
ok, _, sec = send(h, END, 1)
check("윈도우 종료 때 알림", wait_for(lambda t: "PC가 꺼지거나" in t, 1), received)
check(f"종료 처리 5초 안({sec:.2f}초)", sec < 5)
for _ in range(20):
    if p.poll() is not None: break
    time.sleep(0.5)
check("알린 것으로 기록", read()["OffUntold"] is False)
stop(p)

# 6) 서버가 응답하지 않을 때의 윈도우 종료: 5초 안에 끝나고, 못 알린 것으로 남음
web["page"] = "mail"
settings(); p, h = start()
mode["v"] = "hang"; send(h, QUERYEND, 0); ok, _, sec = send(h, END, 1, 0x80000000 - (1 << 32))
check(f"응답 없는 서버여도 5초 안에 종료({sec:.2f}초)", sec < 5)
check("못 알린 것으로 기록(다시 켤 때 알림)", read()["OffUntold"] is True)
stop(p)

# 7) 사용자가 끔(창 닫기 = 종료 설정): 로그아웃 뒤 닫히고 한 번 알림
mode["v"] = "ok"; received.clear()
settings(CloseToTray=False); p, h = start()
u.PostMessageW(h, CLOSE, 0, 0)
for _ in range(60):
    if p.poll() is not None: break
    time.sleep(0.5)
check("사용자가 끄면 꺼짐 알림 한 번", sum("알리미를 껐습니다" in t for _, t in received) == 1, received)
check("프로세스가 끝남", p.poll() is not None)
check("알린 것으로 기록", read()["OffUntold"] is False)
stop(p)

log = DIR / "끊김기록.txt"
print("--- 끊김 기록 ---\n" + (log.read_text(encoding="utf-8-sig") if log.exists() else "(없음)"))
print(f"\n결과: 실패 {fails}")
sys.exit(1 if fails else 0)
