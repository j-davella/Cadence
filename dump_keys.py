"""Dump SolidWorks 2024 keyboard shortcuts: built-in accelerator tables in
sldresu.dll / SLDWORKS.exe, plus user AddArray/SubArray from the registry.
Command names come from LoadString on sldresu.dll. Read-only."""
import ctypes, ctypes.wintypes as wt, winreg, json, sys

k32 = ctypes.WinDLL("kernel32", use_last_error=True)
u32 = ctypes.WinDLL("user32", use_last_error=True)
k32.LoadLibraryExW.restype = wt.HMODULE
k32.LoadLibraryExW.argtypes = [wt.LPCWSTR, wt.HANDLE, wt.DWORD]
u32.LoadStringW.argtypes = [wt.HMODULE, wt.UINT, wt.LPWSTR, ctypes.c_int]
u32.LoadAcceleratorsW.restype = wt.HANDLE
u32.LoadAcceleratorsW.argtypes = [wt.HMODULE, wt.LPCWSTR]
u32.CopyAcceleratorTableW.argtypes = [wt.HANDLE, ctypes.c_void_p, ctypes.c_int]
ENUMPROC = ctypes.WINFUNCTYPE(wt.BOOL, ctypes.c_void_p, ctypes.c_void_p, ctypes.c_void_p, ctypes.c_void_p)
k32.EnumResourceNamesW.argtypes = [wt.HMODULE, ctypes.c_void_p, ENUMPROC, ctypes.c_void_p]

SW = r"C:\Program Files\SOLIDWORKS Corp\SOLIDWORKS"
LOAD_AS_DATA = 0x2 | 0x20  # DATAFILE | IMAGE_RESOURCE
res = k32.LoadLibraryExW(SW + r"\lang\english\sldresu.dll", None, LOAD_AS_DATA)

class ACCEL(ctypes.Structure):
    _fields_ = [("fVirt", ctypes.c_ubyte), ("key", ctypes.c_ushort), ("cmd", ctypes.c_ushort)]

def name(cmd):
    buf = ctypes.create_unicode_buffer(1024)
    n = u32.LoadStringW(res, cmd, buf, 1024)
    s = buf.value if n else ""
    # status-bar strings are "Description\nTooltip"
    parts = s.split("\n")
    return (parts[-1] if len(parts) > 1 else parts[0]).strip()

def keystr(fv, key):
    mods = []
    if fv & 8: mods.append("Ctrl")
    if fv & 4: mods.append("Shift")
    if fv & 16: mods.append("Alt")
    if fv & 1:
        if 0x30 <= key <= 0x5A: k = chr(key)
        elif 0x70 <= key <= 0x87: k = "F%d" % (key - 0x6F)
        else: k = {13: "Enter", 27: "Esc", 32: "Space", 46: "Delete", 9: "Tab", 8: "Backspace",
                   37: "Left", 38: "Up", 39: "Right", 40: "Down", 33: "PgUp", 34: "PgDn",
                   36: "Home", 35: "End", 45: "Insert"}.get(key, "VK%d" % key)
    else:
        k = chr(key)
    return "+".join(mods + [k])

tables = {}
def collect(mod, label):
    names = []
    def cb(h, t, n, l):
        names.append(ctypes.wstring_at(n) if n > 0xFFFF else n)
        return True
    proc = ENUMPROC(cb)
    k32.EnumResourceNamesW(mod, 9, proc, None)
    for n in names:
        h = u32.LoadAcceleratorsW(mod, n if isinstance(n, str) else ctypes.cast(ctypes.c_void_p(n), wt.LPCWSTR))
        cnt = u32.CopyAcceleratorTableW(h, None, 0)
        arr = (ACCEL * cnt)()
        u32.CopyAcceleratorTableW(h, arr, cnt)
        tables["%s:%s" % (label, n)] = [(a.fVirt, a.key, a.cmd) for a in arr]

collect(res, "sldresu")
exe = k32.LoadLibraryExW(SW + r"\SLDWORKS.exe", None, LOAD_AS_DATA)
if exe: collect(exe, "exe")

def reg(sub):
    out = []
    p = r"Software\SolidWorks\SOLIDWORKS 2024\Customization\tPlate0\Custom Accelerators\\" + sub
    try:
        k = winreg.OpenKey(winreg.HKEY_CURRENT_USER, p.replace("\\\\", "\\"))
    except OSError:
        return out
    i = 0
    while True:
        try: s = winreg.EnumKey(k, i)
        except OSError: break
        sk = winreg.OpenKey(k, s)
        out.append((winreg.QueryValueEx(sk, "fVirt")[0], winreg.QueryValueEx(sk, "key")[0], winreg.QueryValueEx(sk, "cmd")[0]))
        i += 1
    return out

add, sub = reg("AddArray"), reg("SubArray")
for t, rows in tables.items():
    print("== table", t, len(rows))
    for fv, key, cmd in rows:
        print("  %-14s %6d  %s" % (keystr(fv, key), cmd, name(cmd)))
print("== user REMOVED defaults")
for fv, key, cmd in sub: print("  %-14s %6d  %s" % (keystr(fv, key), cmd, name(cmd)))
print("== user ADDED")
for fv, key, cmd in add: print("  %-14s %6d  %s" % (keystr(fv, key), cmd, name(cmd)))

# Effective map: biggest default table, minus SubArray, plus AddArray
main = max(tables.values(), key=len) if tables else []
eff = {(fv | 3, key): cmd for fv, key, cmd in main}
for fv, key, cmd in sub:
    if eff.get((fv | 3, key)) == cmd: eff.pop((fv | 3, key))
for fv, key, cmd in add: eff[(fv | 3, key)] = cmd
result = [{"keys": keystr(fv, key), "cmd": cmd, "name": name(cmd)} for (fv, key), cmd in sorted(eff.items(), key=lambda x: (x[0][0], x[0][1]))]
json.dump(result, open(sys.argv[1] if len(sys.argv) > 1 else "keymap.json", "w"), indent=1)
print("== EFFECTIVE")
for r in result: print("  %-14s %s" % (r["keys"], r["name"]))
