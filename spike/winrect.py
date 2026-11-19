import ctypes, ctypes.wintypes as wt, sys
u = ctypes.windll.user32; u.SetProcessDPIAware()
h = u.FindWindowW(None, sys.argv[1]); r = wt.RECT(); u.GetClientRect(h, ctypes.byref(r))
p = wt.POINT(0, 0); u.ClientToScreen(h, ctypes.byref(p))
print(p.x, p.y, r.right - r.left, r.bottom - r.top)
