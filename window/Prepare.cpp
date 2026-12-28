#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <shellapi.h>
#include <string>
#include <algorithm>
#include <cwchar>
#include <charconv>
#pragma comment(linker, "\"/manifestdependency:type='win32' name='Microsoft.Windows.Common-Controls' version='6.0.0.0' processorArchitecture='*' publicKeyToken='6595b64144ccf1df' language='*'\"")

namespace {
using std::wstring;
constexpr wchar_t name[]=L"Cat Cursor Compact";
const COLORREF ink=RGB(34,34,48),secondary=RGB(77,79,92),green=RGB(5,102,81),paper=RGB(250,249,246);
HBRUSH background;
HWND win,brand,version,header,copy,phase,level,footer,go,cancel,openLog;
constexpr int logId=101;
HFONT fonts[5]{};
enum Mode{Intro,Busy,Done,Error};
Mode mode=Intro;
HANDLE job{},child{},pipeRead{};
UINT dpi=96;
bool contrast,logReady,reported;
int pct=0;
std::string buffer;
wstring root,last;
ULONGLONG began=0;
int px(int n){return MulDiv(n,dpi,96);}
void close(HANDLE &h){if(h&&h!=INVALID_HANDLE_VALUE)CloseHandle(h);h=nullptr;}
void stop(){
    KillTimer(win,1);
    close(job);close(child);close(pipeRead);buffer.clear();
}
void text(HWND label,const wchar_t* s){SetWindowTextW(label,s);}
void logEvent(const wchar_t* message,DWORD code){
    // Cover failures before the worker can open its log. Never follow a log
    // file symlink or write through a hard link into another file.
    logReady=false;
    const auto dir=root+L"Setup";
    const DWORD attr=GetFileAttributesW(dir.c_str());
    if(attr==INVALID_FILE_ATTRIBUTES||(attr&FILE_ATTRIBUTE_REPARSE_POINT))return;
    HANDLE f=CreateFileW((dir+L"\\setup.log").c_str(),FILE_APPEND_DATA|FILE_READ_ATTRIBUTES,
        FILE_SHARE_READ|FILE_SHARE_WRITE,nullptr,OPEN_ALWAYS,FILE_FLAG_OPEN_REPARSE_POINT,nullptr);
    if(f==INVALID_HANDLE_VALUE)return;
    BY_HANDLE_FILE_INFORMATION info{};
    if(GetFileInformationByHandle(f,&info)&&info.nNumberOfLinks==1&&!(info.dwFileAttributes&FILE_ATTRIBUTE_REPARSE_POINT)){
        SYSTEMTIME t{};GetSystemTime(&t);
        wchar_t line[512];
        swprintf_s(line,L"%04u-%02u-%02uT%02u:%02u:%02uZ  setup 6.0.2 window code=%lu kitChars=%zu  %.300s\r\n",
            t.wYear,t.wMonth,t.wDay,t.wHour,t.wMinute,t.wSecond,code,root.size()-1,message);
        char utf8[2048];DWORD written=0;
        int n=WideCharToMultiByte(CP_UTF8,0,line,-1,utf8,sizeof(utf8),nullptr,nullptr);
        if(n>1)logReady=WriteFile(f,utf8,DWORD(n-1),&written,nullptr)&&written==DWORD(n-1);
    }
    close(f);
}
void showLog(){
    wchar_t dir[MAX_PATH];
    UINT n=GetSystemDirectoryW(dir,MAX_PATH);
    if(n&&n<MAX_PATH){
        auto editor=wstring(dir)+L"\\notepad.exe";
        auto cmd=L"\""+editor+L"\" \""+root+L"Setup\\setup.log\"";
        STARTUPINFOW si{};si.cb=sizeof(si);PROCESS_INFORMATION pi{};
        if(CreateProcessW(editor.c_str(),cmd.data(),nullptr,nullptr,FALSE,0,nullptr,dir,&si,&pi)){
            close(pi.hThread);close(pi.hProcess);return;
        }
    }
    MessageBoxW(win,(root+L"Setup\\setup.log").c_str(),L"Open this file in a text editor",MB_OK);
}
void update(Mode state){
    mode=state;
    if(mode==Intro){
        text(header,L"Prepare Cat Cursor");
        text(copy,L"Keep this folder together. Setup checks every file and places the app beside this installer.");
        text(phase,L"Ready to start");text(level,L"");text(go,L"Start");text(cancel,L"Cancel");
        text(footer,L"One-time offline setup. Your current cursor stays as it is.");
    }else if(mode==Busy){
        text(header,L"Checking your download");
        text(copy,L"Keep this window open while Cat Cursor checks the app and animation files.");
        text(phase,L"Starting up");text(level,L"0%");text(footer,L"Preparing files offline");
        text(cancel,L"Cancel");
    }else if(mode==Done){
        pct=100;
        text(header,L"Your cat is ready");
        text(copy,L"Search for Cat Cursor in Start, or open Cat Cursor with dot.exe in the Cat Cursor Compact folder.");
        text(phase,L"Ready to use");text(level,L"100%");text(go,L"Open folder");text(cancel,L"Close");
        text(footer,L"Keep the App folder beside the launcher.");
    }else{
        text(header,L"Setup stopped");
        text(copy,last.c_str());
        text(phase,pct?L"Setup stopped before completion.":L"Setup could not start.");
        text(level,L"");text(go,L"Retry");text(cancel,L"Close");
        text(footer,logReady?L"Details saved in Setup\\setup.log":L"Could not save a log here. Use a writable folder.");
    }
    ShowWindow(openLog,mode==Error&&logReady?SW_SHOW:SW_HIDE);
    EnableWindow(go,mode!=Busy); ShowWindow(go,mode==Busy?SW_HIDE:SW_SHOW);
    SetFocus(mode==Busy?cancel:go);
    InvalidateRect(win,nullptr,TRUE);
}
void fail(const wchar_t *cause,DWORD code=GetLastError()){
    stop();last=cause;logEvent(cause,code);update(Error);
}
void consume(){
    char buf[4096];
    for(int step=0;step<64;step++){
        DWORD avail=0,n=0;
        if(!PeekNamedPipe(pipeRead,nullptr,0,nullptr,&avail,nullptr)||!avail)break;
        if(!ReadFile(pipeRead,buf,std::min<DWORD>(sizeof(buf),avail),&n,nullptr)||!n)break;
        buffer.append(buf,n);
        for(size_t pos;(pos=buffer.find('\n'))!=std::string::npos;){
            auto line=buffer.substr(0,pos);
            buffer.erase(0,pos+1);
            if(line.size()&&line.back()=='\r')line.pop_back();
            auto bar=line.find('|');
            if(!bar||bar>3||line.size()<=bar+1)continue;
            int value;
            auto r=std::from_chars(line.data(),line.data()+bar,value);
            if(r.ec!=std::errc{}||r.ptr!=line.data()+bar)continue;
            pct=std::clamp(value,0,100);
            auto msg=line.substr(bar+1,300);
            reported=msg.starts_with("Error: ");
            if(reported)msg.erase(0,7);
            last.assign(msg.begin(),msg.end());
            text(phase,last.c_str());text(level,(std::to_wstring(pct)+L"%").c_str());
            RECT meter{px(32),px(217),px(516),px(232)};
            InvalidateRect(win,&meter,FALSE);
        }
        if(buffer.size()>8192)buffer.clear();
    }
}
void tick(){
    consume();
    auto secs=(GetTickCount64()-began)/1000;
    wchar_t clock[100];
    swprintf_s(clock,L"Preparing files offline    %llu min %02llu sec",secs/60,secs%60);
    static ULONGLONG previous=~0ULL;
    if(previous!=secs){text(footer,clock);previous=secs;}
    if(WaitForSingleObject(child,0)!=WAIT_OBJECT_0)return;
    consume();
    DWORD code=1;GetExitCodeProcess(child,&code);
    stop();
    if(code){
        if(!reported)last=L"The setup tool stopped unexpectedly (code "+std::to_wstring(code)+L"). Extract the entire ZIP to a new folder and retry.";
        logEvent(last.c_str(),code);
    }
    if(code==0&&(GetFileAttributesW((root+L"Cat Cursor Compact\\Cat Cursor with dot.exe").c_str())==INVALID_FILE_ATTRIBUTES)){
        fail(L"Could not find the completed folder.");return;
    }
    update(code==0?Done:Error);
#ifdef TEST_UI
    PostQuitMessage(code?int(code):pct==100&&last==L"Fixture success"?0:99);
#endif
}
void start(){
    last.clear();pct=0;reported=false;
    if((root+L"Setup\\prepare.cjs").size()>=MAX_PATH){
        fail(L"Folder path too long. Move the whole kit to a shorter path, then retry.",ERROR_FILENAME_EXCED_RANGE);return;
    }
    const auto dir=root+L"Setup",exe=dir+L"\\node.exe",js=dir+L"\\prepare.cjs";
    if(GetFileAttributesW(exe.c_str())==INVALID_FILE_ATTRIBUTES||GetFileAttributesW(js.c_str())==INVALID_FILE_ATTRIBUTES){
        fail(L"Missing Setup files. Use Extract All first.");return;
    }
    job=CreateJobObjectW(nullptr,nullptr);
    JOBOBJECT_EXTENDED_LIMIT_INFORMATION info{};
    info.BasicLimitInformation.LimitFlags=JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
    if(!job||!SetInformationJobObject(job,JobObjectExtendedLimitInformation,&info,sizeof(info))){
        fail(L"Windows could not isolate the setup process.");return;
    }
    SECURITY_ATTRIBUTES sa{sizeof(sa),nullptr,TRUE};
    HANDLE write=nullptr;
    if(!CreatePipe(&pipeRead,&write,&sa,0)||!SetHandleInformation(pipeRead,HANDLE_FLAG_INHERIT,0)){
        auto error=GetLastError();close(write);fail(L"Could not prepare the progress display.",error);return;
    }
    HANDLE input=CreateFileW(L"NUL",GENERIC_READ,FILE_SHARE_READ|FILE_SHARE_WRITE,&sa,OPEN_EXISTING,0,nullptr);
    STARTUPINFOW si{};si.cb=sizeof(si);
    si.dwFlags=STARTF_USESTDHANDLES;si.hStdOutput=si.hStdError=write;si.hStdInput=input;
    PROCESS_INFORMATION pi{};
    wstring cmd=L"\""+exe+L"\" \""+js+L"\" --interactive-install";
    SetEnvironmentVariableW(L"NODE_OPTIONS",nullptr);SetEnvironmentVariableW(L"NODE_PATH",nullptr);
    BOOL ok=CreateProcessW(exe.c_str(),cmd.data(),nullptr,nullptr,TRUE,CREATE_SUSPENDED|CREATE_NO_WINDOW,nullptr,dir.c_str(),&si,&pi);
    auto error=GetLastError();
    close(write);close(input);
    if(!ok){fail(L"Windows could not start the local setup tool. Extract the entire ZIP to a writable folder.",error);return;}
    child=pi.hProcess;
    if(!AssignProcessToJobObject(job,child)||ResumeThread(pi.hThread)==DWORD(-1)){
        error=GetLastError();
        TerminateProcess(child,1);close(pi.hThread);fail(L"Windows prevented the setup from starting.",error);return;
    }
    close(pi.hThread);began=GetTickCount64();
    if(!SetTimer(win,1,200,nullptr)){fail(L"Could not start the progress timer.");return;}
    update(Busy);
}

void layout(){
    for(auto &f:fonts)if(f)DeleteObject(f);
    int sizes[]={14,16,26,15,13},weights[]={600,400,600,600,400};
    for(int i=0;i<5;i++)fonts[i]=CreateFontW(-px(sizes[i]),0,0,0,weights[i],0,0,0,DEFAULT_CHARSET,0,0,CLEARTYPE_QUALITY,0,L"Segoe UI");
    auto place=[](HWND h,int x,int y,int w,int hh,int font){
        MoveWindow(h,px(x),px(y),px(w),px(hh),TRUE);
        SendMessageW(h,WM_SETFONT,(WPARAM)fonts[font],TRUE);
    };
    place(brand,75,32,240,24,3);place(version,344,34,172,23,4);
    place(header,32,82,484,39,2);place(copy,32,127,484,58,1);
    place(phase,32,190,428,24,0);place(level,462,190,54,24,0);
    place(footer,32,243,484,24,4);place(openLog,32,297,114,39,0);place(cancel,268,297,104,39,0);place(go,382,297,134,39,0);
    InvalidateRect(win,nullptr,TRUE);
}
HWND label(DWORD style=0){return CreateWindowExW(0,L"STATIC",L"",WS_CHILD|WS_VISIBLE|SS_NOPREFIX|style,0,0,0,0,win,nullptr,nullptr,nullptr);}
void button(DRAWITEMSTRUCT &di){
    bool solid=di.hwndItem==go;
    COLORREF bg=solid?green:RGB(236,234,229),fg=solid?RGB(255,255,255):ink;
    if(di.itemState&ODS_SELECTED)bg=solid?RGB(0,73,59):RGB(218,216,210);
    if(contrast){bg=GetSysColor(solid?COLOR_HIGHLIGHT:COLOR_BTNFACE);fg=GetSysColor(solid?COLOR_HIGHLIGHTTEXT:COLOR_BTNTEXT);}
    auto fill=CreateSolidBrush(bg);
    HDC dc=di.hDC;
    int saved=SaveDC(dc);
    FillRect(dc,&di.rcItem,background);
    SelectObject(dc,fill);SelectObject(dc,GetStockObject(NULL_PEN));
    RoundRect(dc,0,0,di.rcItem.right,di.rcItem.bottom,px(14),px(14));
    SelectObject(dc,fonts[0]);SetBkMode(dc,TRANSPARENT);SetTextColor(dc,fg);
    wchar_t value[64];GetWindowTextW(di.hwndItem,value,64);
    DrawTextW(dc,value,-1,&di.rcItem,DT_SINGLELINE|DT_VCENTER|DT_CENTER);
    if((di.itemState&ODS_FOCUS)&&!(di.itemState&ODS_NOFOCUSRECT)){
        RECT rect=di.rcItem;InflateRect(&rect,-px(5),-px(5));DrawFocusRect(dc,&rect);
    }
    RestoreDC(dc,saved);DeleteObject(fill);
}
LRESULT CALLBACK proc(HWND h,UINT m,WPARAM w,LPARAM l){
    switch(m){
    case WM_CREATE:{
        win=h;dpi=GetDpiForWindow(h);
        HIGHCONTRASTW hc{};hc.cbSize=sizeof(hc);SystemParametersInfoW(SPI_GETHIGHCONTRAST,sizeof(hc),&hc,0);
        contrast=!!(hc.dwFlags&HCF_HIGHCONTRASTON);
        background=CreateSolidBrush(contrast?GetSysColor(COLOR_WINDOW):paper);
        brand=label();version=label(SS_RIGHT);header=label();copy=label();
        phase=label(SS_ENDELLIPSIS);level=label(SS_RIGHT);footer=label();
        text(brand,name);text(version,L"6.0.2  ·  Offline setup");
        auto make=[&](int id){return CreateWindowExW(0,L"BUTTON",L"",WS_VISIBLE|WS_CHILD|WS_TABSTOP|BS_OWNERDRAW,
                                                  0,0,0,0,h,(HMENU)(INT_PTR)id,nullptr,nullptr);};
        go=make(IDOK);cancel=make(IDCANCEL);openLog=make(logId);text(openLog,L"Open log");layout();update(Intro);
        return 0;
    }
    case WM_CTLCOLORSTATIC:{
        auto dc=(HDC)w;
        HWND item=(HWND)l;
        COLORREF tint=(item==footer||item==copy||item==version)?secondary:item==level||item==brand?green:ink;
        SetTextColor(dc,contrast?GetSysColor(COLOR_WINDOWTEXT):tint);SetBkMode(dc,TRANSPARENT);
        return (LRESULT)background;
    }
    case WM_DRAWITEM:button(*reinterpret_cast<DRAWITEMSTRUCT*>(l));return TRUE;
    case WM_DPICHANGED:{
        dpi=HIWORD(w);auto r=(RECT*)l;
        SetWindowPos(h,nullptr,r->left,r->top,r->right-r->left,r->bottom-r->top,SWP_NOZORDER|SWP_NOACTIVATE);
        layout();return 0;
    }
    case WM_ERASEBKGND:return 1;
    case WM_PAINT:{
        PAINTSTRUCT ps{};auto dc=BeginPaint(h,&ps);
        FillRect(dc,&ps.rcPaint,background);
        DrawIconEx(dc,px(32),px(25),(HICON)GetClassLongPtrW(h,GCLP_HICON),px(32),px(32),0,nullptr,DI_NORMAL);
        auto bar=[&](int y,int width,int height,COLORREF color){
            RECT rect{px(32),px(y),px(32+width),px(y+height)};auto brush=CreateSolidBrush(color);
            FillRect(dc,&rect,brush);DeleteObject(brush);
        };
        const auto line=contrast?GetSysColor(COLOR_WINDOWTEXT):RGB(222,224,219);
        bar(222,484,6,line);
        if(pct>0)bar(222,484*pct/100,6,contrast?GetSysColor(COLOR_HIGHLIGHT):green);
        bar(278,484,1,line);EndPaint(h,&ps);return 0;
    }
    case WM_TIMER:if(mode==Busy)tick();return 0;
    case WM_COMMAND:
        if(LOWORD(w)==logId&&mode==Error&&logReady)showLog();
        else if(LOWORD(w)==IDOK){
            if(mode==Done){
                wstring path=root+L"Cat Cursor Compact";
                if((INT_PTR)ShellExecuteW(h,L"open",path.c_str(),nullptr,nullptr,SW_SHOWNORMAL)<=32)
                    MessageBoxW(h,path.c_str(),L"Find your cat here",MB_OK);
                else DestroyWindow(h);
            }else if(mode!=Busy)start();
        }else if(LOWORD(w)==IDCANCEL)SendMessageW(h,WM_CLOSE,0,0);
        return 0;
    case WM_CLOSE:
        if(mode==Busy&&MessageBoxW(h,L"Stop preparing Cat Cursor? Run setup again to resume.",
                    name,MB_YESNO|MB_DEFBUTTON2|MB_ICONQUESTION)!=IDYES)return 0;
        if(mode==Busy){stop();logEvent(L"Stopped by user",ERROR_CANCELLED);}
        DestroyWindow(h);return 0;
    case WM_DESTROY:
        stop();for(auto f:fonts)DeleteObject(f);DeleteObject(background);PostQuitMessage(0);return 0;
    }
    return DefWindowProcW(h,m,w,l);
}
}
int WINAPI wWinMain(HINSTANCE instance,HINSTANCE,PWSTR,int){
    SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
    wchar_t path[32768];DWORD n=GetModuleFileNameW(nullptr,path,32768);
    if(!n||n>=32768)return 2;
    root=wstring(path,n);root.resize(root.find_last_of(L'\\')+1);
    HANDLE single=CreateMutexW(nullptr,TRUE,L"Local\\CatCursorSetupV400_580282d3");
    if(!single||GetLastError()==ERROR_ALREADY_EXISTS){
        MessageBoxW(nullptr,L"Another Cat Cursor setup window is open.",name,MB_OK);return 3;
    }
    WNDCLASSW wc{};wc.hInstance=instance;wc.lpszClassName=L"CatCursor.Prepare.9";
    wc.hCursor=LoadCursorW(nullptr,IDC_ARROW);wc.hIcon=LoadIconW(instance,MAKEINTRESOURCE(1));
    wc.lpfnWndProc=proc;
    if(!RegisterClassW(&wc))return 4;
    dpi=GetDpiForSystem();
    DWORD style=WS_CAPTION|WS_SYSMENU|WS_MINIMIZEBOX|WS_CLIPCHILDREN;
    RECT r{0,0,px(548),px(365)},work{};AdjustWindowRectExForDpi(&r,style,FALSE,0,dpi);
    SystemParametersInfoW(SPI_GETWORKAREA,0,&work,0);
    int width=r.right-r.left,height=r.bottom-r.top;
    if(!CreateWindowExW(0,wc.lpszClassName,L"Prepare Cat Cursor",style,(work.left+work.right-width)/2,
          (work.top+work.bottom-height)/2,width,height,nullptr,nullptr,instance,nullptr))return 5;
#ifdef TEST_UI
    if(root.find(L"\\window\\fixture\\")==wstring::npos)return 98;
    start();if(mode==Error)return 97;
#else
    ShowWindow(win,SW_SHOWNORMAL);UpdateWindow(win);SetFocus(go);
#endif
    MSG msg{};
    while(GetMessageW(&msg,nullptr,0,0)>0){
        if(msg.message==WM_KEYDOWN&&(msg.wParam==VK_RETURN||msg.wParam==VK_ESCAPE)){
            int command=msg.wParam==VK_ESCAPE||GetFocus()==cancel?IDCANCEL:GetFocus()==openLog?logId:IDOK;
            SendMessageW(win,WM_COMMAND,command,0);continue;
        }
        if(!IsDialogMessageW(win,&msg)){TranslateMessage(&msg);DispatchMessageW(&msg);}
    }
    close(single);return (int)msg.wParam;
}
