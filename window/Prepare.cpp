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
HWND win,brand,version,header,copy,phase,level,footer,go,cancel;
HFONT fonts[5]{};
enum Mode{Intro,Busy,Done,Error};
Mode mode=Intro;
HANDLE job{},child{},pipeRead{};
UINT dpi=96;
bool contrast;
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
void update(Mode state){
    mode=state;
    if(mode==Intro){
        text(header,L"Prepare Cat Cursor");
        text(copy,L"Allow 5–20 minutes and 3 GB of free space. Slower PCs may take longer. You can stop and resume later.");
        text(phase,L"Ready to start");text(level,L"");text(go,L"Start");text(cancel,L"Cancel");
        text(footer,L"One-time offline setup. Your current cursor stays as it is.");
    }else if(mode==Busy){
        text(header,L"Building the animation");
        text(copy,L"Keep this window open while Cat Cursor creates the files. You can keep using your PC.");
        text(phase,L"Starting up");text(level,L"0%");text(footer,L"Preparing files offline");
        text(cancel,L"Cancel");
    }else if(mode==Done){
        pct=100;
        text(header,L"Your cat is ready");
        text(copy,L"Open the Cat Cursor Compact folder and double-click Cat Cursor with dot.exe to start.");
        text(phase,L"Ready to use");text(level,L"100%");text(go,L"Open folder");text(cancel,L"Close");
        text(footer,L"Keep the App folder beside the launcher.");
    }else{
        text(header,L"Setup stopped");
        text(copy,L"Check the free space and make sure you extracted the entire ZIP to a writable folder.");
        text(phase,last.c_str());text(level,L"");text(go,L"Retry");text(cancel,L"Close");
        text(footer,L"See Setup\\setup.log for details.");
    }
    EnableWindow(go,mode!=Busy); ShowWindow(go,mode==Busy?SW_HIDE:SW_SHOW);
    SetFocus(mode==Busy?cancel:go);
    InvalidateRect(win,nullptr,TRUE);
}
void fail(const wchar_t *cause){stop();last=cause;update(Error);}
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
    if(code&&last.empty())last=L"Could not prepare the files.";
    if(code==0&&(GetFileAttributesW((root+L"Cat Cursor Compact\\Cat Cursor with dot.exe").c_str())==INVALID_FILE_ATTRIBUTES)){
        fail(L"Could not find the completed folder.");return;
    }
    update(code==0?Done:Error);
#ifdef TEST_UI
    PostQuitMessage(code?int(code):pct==100&&last==L"Fixture success"?0:99);
#endif
}
void start(){
    last.clear();pct=0;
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
        close(write);fail(L"Could not prepare the progress display.");return;
    }
    HANDLE input=CreateFileW(L"NUL",GENERIC_READ,FILE_SHARE_READ|FILE_SHARE_WRITE,&sa,OPEN_EXISTING,0,nullptr);
    STARTUPINFOW si{};si.cb=sizeof(si);
    si.dwFlags=STARTF_USESTDHANDLES;si.hStdOutput=si.hStdError=write;si.hStdInput=input;
    PROCESS_INFORMATION pi{};
    wstring cmd=L"\""+exe+L"\" \""+js+L"\"";
    SetEnvironmentVariableW(L"NODE_OPTIONS",nullptr);SetEnvironmentVariableW(L"NODE_PATH",nullptr);
    BOOL ok=CreateProcessW(exe.c_str(),cmd.data(),nullptr,nullptr,TRUE,CREATE_SUSPENDED|CREATE_NO_WINDOW,nullptr,dir.c_str(),&si,&pi);
    close(write);close(input);
    if(!ok){fail(L"Could not start the local setup tool.");return;}
    child=pi.hProcess;
    if(!AssignProcessToJobObject(job,child)||ResumeThread(pi.hThread)==DWORD(-1)){
        TerminateProcess(child,1);close(pi.hThread);fail(L"Windows prevented the setup from starting.");return;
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
    place(footer,32,243,484,24,4);place(cancel,268,297,104,39,0);place(go,382,297,134,39,0);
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
        text(brand,name);text(version,L"4.0.0 Direct");
        auto make=[&](int id){return CreateWindowExW(0,L"BUTTON",L"",WS_VISIBLE|WS_CHILD|WS_TABSTOP|BS_OWNERDRAW,
                                                  0,0,0,0,h,(HMENU)(INT_PTR)id,nullptr,nullptr);};
        go=make(IDOK);cancel=make(IDCANCEL);layout();update(Intro);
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
        if(LOWORD(w)==IDOK){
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
            SendMessageW(win,WM_COMMAND,msg.wParam==VK_ESCAPE||GetFocus()==cancel?IDCANCEL:IDOK,0);continue;
        }
        if(!IsDialogMessageW(win,&msg)){TranslateMessage(&msg);DispatchMessageW(&msg);}
    }
    close(single);return (int)msg.wParam;
}
