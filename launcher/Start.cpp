#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <string>
#include <cwchar>
// Portable launcher. No setup, no shell, no search path and no forwarded arguments.
// --check invokes the packaged app's private, offline motion test and returns its exit code.
int WINAPI wWinMain(HINSTANCE,HINSTANCE,PWSTR arg,int) {
    bool check=wcscmp(arg,L"--check")==0;
    if(*arg&&!check) return 2;
    wchar_t path[32768];
    DWORD n=GetModuleFileNameW(nullptr,path,32768);
    if(!n||n>=32768) return 3;
    std::wstring dir(path,n);
    dir.resize(dir.find_last_of(L'\\')+1);
    dir+=L"App";
    // Validate data lengths once at launch. No file contents are read here.
    struct Item { const wchar_t *name; unsigned long size; };
    static const Item bundle[]={
#include "Assets.h"
    };
    for(auto& item:bundle) {
        WIN32_FILE_ATTRIBUTE_DATA meta{};
        auto file=dir+L"\\"+item.name;
        if(!GetFileAttributesExW(file.c_str(),GetFileExInfoStandard,&meta)||
           (meta.dwFileAttributes&FILE_ATTRIBUTE_DIRECTORY)||meta.nFileSizeHigh||meta.nFileSizeLow!=item.size) {
            auto text=std::wstring(L"The copy of Cat Cursor is incomplete.\n\nCheck ")+item.name+
                L".\nExtract the entire ZIP into a new folder, then open the launcher there.";
            if(!check)MessageBoxW(nullptr,text.c_str(),L"Cat Cursor",MB_OK|MB_ICONWARNING);
            return 6;
        }
    }
    // Ordinary users need a writable folder for their local coat and preferences.
    const auto temp=dir+L"\\.cursor-write-"+std::to_wstring(GetCurrentProcessId())+L"-"+std::to_wstring(GetTickCount64());
    HANDLE probe=CreateFileW(temp.c_str(),GENERIC_WRITE|DELETE,0,nullptr,CREATE_NEW,
                             FILE_ATTRIBUTE_TEMPORARY|FILE_FLAG_DELETE_ON_CLOSE,nullptr);
    if(probe==INVALID_HANDLE_VALUE){
        if(!check) MessageBoxW(nullptr,L"Move Cat Cursor to a folder where you can save changes, such as Documents. Then open it again.",L"Cat Cursor",MB_OK|MB_ICONWARNING);
        return 7;
    }
    CloseHandle(probe);
    const auto exe=dir+L"\\CatCursorCompact.exe";
    auto cmd=L"\""+exe+(check?L"\" --motion-test":L"\" --dot");
    PROCESS_INFORMATION p{};
    STARTUPINFOW si{};
    si.cb=sizeof(si);
    if(!CreateProcessW(exe.c_str(),cmd.data(),nullptr,nullptr,FALSE,0,nullptr,dir.c_str(),&si,&p)){
        if(!check) MessageBoxW(nullptr,L"Extract the complete ZIP to a local folder. Keep the App folder beside this launcher.",L"Cat Cursor",MB_OK|MB_ICONWARNING);
        return 4;
    }
    CloseHandle(p.hThread);
    DWORD code=0;
    if(check){
        if(WaitForSingleObject(p.hProcess,30000)!=WAIT_OBJECT_0||!GetExitCodeProcess(p.hProcess,&code))code=5;
    }
    CloseHandle(p.hProcess);
    return static_cast<int>(code);
}

