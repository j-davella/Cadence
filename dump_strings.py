import ctypes, ctypes.wintypes as wt, sys
k32=ctypes.WinDLL("kernel32"); u32=ctypes.WinDLL("user32")
k32.LoadLibraryExW.restype=wt.HMODULE; k32.LoadLibraryExW.argtypes=[wt.LPCWSTR,wt.HANDLE,wt.DWORD]
u32.LoadStringW.argtypes=[wt.HMODULE,wt.UINT,wt.LPWSTR,ctypes.c_int]
h=k32.LoadLibraryExW(r"C:\Program Files\SOLIDWORKS Corp\SOLIDWORKS\lang\english\sldresu.dll",None,0x22)
b=ctypes.create_unicode_buffer(2048)
with open(sys.argv[1],"w",encoding="utf-8") as f:
    for i in range(1,65536):
        if u32.LoadStringW(h,i,b,2048): f.write("%d\t%s\n"%(i,b.value.replace("\n"," || ").replace("\r","")))
