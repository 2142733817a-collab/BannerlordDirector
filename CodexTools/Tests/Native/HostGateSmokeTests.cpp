#define WIN32_LEAN_AND_MEAN
#include <Windows.h>
#include <algorithm>
#include <iostream>
#include <iterator>
#include <limits>
#include <string>
#include <vector>

// Run in a fresh test process, never in the game. No host image is loaded here.
int wmain(int argc,wchar_t** argv) {
    if(argc!=3 || GetModuleHandleW(L"TaleWorlds.Native.dll")) { std::cerr<<"Usage: HostGateSmokeTests.exe <absolute plugin DLL> <absolute test log>\n"; return 2; }
    HMODULE plugin=LoadLibraryExW(argv[1],nullptr,LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR|LOAD_LIBRARY_SEARCH_DEFAULT_DIRS);
    if(!plugin){ std::cerr<<"Plugin load failed: "<<GetLastError()<<'\n'; return 1; }
    using Initialize=int (__cdecl*)(const wchar_t*);
    using GetStatus=int (__cdecl*)(wchar_t*,int);
    auto initialize=reinterpret_cast<Initialize>(GetProcAddress(plugin,"BAR_Initialize"));
    auto getStatus=reinterpret_cast<GetStatus>(GetProcAddress(plugin,"BAR_GetStatus"));
    using Bind=int (__cdecl*)(void*);
    auto bind=reinterpret_cast<Bind>(GetProcAddress(plugin,"BAR_BindRecordingOwner"));
    auto cancel=reinterpret_cast<Bind>(GetProcAddress(plugin,"BAR_CancelRecordingOwner"));
    auto checkReady=reinterpret_cast<GetStatus>(GetProcAddress(plugin,"BAR_CheckRecordingReady"));
    auto getRecording=reinterpret_cast<GetStatus>(GetProcAddress(plugin,"BAR_GetRecordingResult"));
    using Prepare=int (__cdecl*)(float,wchar_t*,int);
    auto prepare=reinterpret_cast<Prepare>(GetProcAddress(plugin,"BAR_PrepareRecording"));
    using PreviewGuardReady=int (__cdecl*)();
    auto previewGuardReady=reinterpret_cast<PreviewGuardReady>(GetProcAddress(plugin,"BAR_RecordingPreviewGuardReady"));
    if(!previewGuardReady || previewGuardReady()!=0){std::cerr<<"Missing host must not advertise recording preview isolation\n";return 1;}
    if(!prepare || !checkReady || !bind || !cancel || !getRecording || bind(nullptr)!=0 || bind(reinterpret_cast<void*>(1))!=0 || cancel(nullptr)!=0){
        std::cerr<<"Recording exports missing or disabled host accepted an owner\n"; return 1;
    }
    wchar_t reason[128]{};
    if(checkReady(reason,128)!=0 || reason[0]==0){std::cerr<<"Missing host readiness was not rejected/diagnosed\n";return 1;}
    wchar_t one[2]={L'!',L'!'};
    if(checkReady(one,1)!=0 || one[0]!=0 || one[1]!=L'!'){std::cerr<<"One-char readiness output overflow\n";return 1;}
    one[0]=L'!';
    if(checkReady(one,0)!=0 || one[0]!=L'!' || checkReady(nullptr,0)!=0){std::cerr<<"Zero-capacity readiness output unsafe\n";return 1;}
    wchar_t limited[4]={L'!',L'!',L'!',L'!'};
    if(checkReady(limited,3)!=0 || limited[2]!=0 || limited[3]!=L'!'){std::cerr<<"Readiness reason was not bounded\n";return 1;}
    reason[0]=0;
    if(prepare(60.0f,reason,128)!=0 || reason[0]==0){std::cerr<<"Missing host sampling preparation was not rejected/diagnosed\n";return 1;}
    one[0]=L'!';
    if(prepare(60.0f,one,1)!=0 || one[0]!=0 || one[1]!=L'!'){std::cerr<<"One-char preparation output overflow\n";return 1;}
    one[0]=L'!';
    if(prepare(60.0f,one,0)!=0 || one[0]!=L'!' || prepare(60.0f,nullptr,0)!=0 ||
       prepare(60.0f,one,-1)!=0 || one[0]!=L'!'){std::cerr<<"Zero/negative-capacity preparation output unsafe\n";return 1;}
    std::fill(std::begin(limited),std::end(limited),L'!');
    if(prepare(60.0f,limited,3)!=0 || limited[2]!=0 || limited[3]!=L'!'){std::cerr<<"Preparation reason was not bounded\n";return 1;}
    for(const float invalid:{0.0f,-1.0f,241.0f,std::numeric_limits<float>::quiet_NaN(),std::numeric_limits<float>::infinity()}){
        reason[0]=0;
        if(prepare(invalid,reason,128)!=0 || reason[0]==0){std::cerr<<"Invalid FPS was not rejected/diagnosed\n";return 1;}
    }
    const int recordSize=getRecording(nullptr,0);
    if(recordSize<2 || recordSize>32768){std::cerr<<"Invalid recording query size\n";return 1;}
    std::vector<wchar_t> record(static_cast<std::size_t>(recordSize));
    if(getRecording(record.data(),recordSize)!=recordSize || record.back()!=0 ||
       std::wstring(record.data()).find(L"\"state\":\"unbound\"")==std::wstring::npos ||
       std::wstring(record.data()).find(L"\"fps\":null")==std::wstring::npos){std::cerr<<"Invalid unbound recording JSON\n";return 1;}
    const std::wstring unbound(record.data());
    if(unbound.find(L"\"frame_count_source\":\"not_captured\"")==std::wstring::npos ||
       unbound.find(L"\"sampling_configuration\":null")==std::wstring::npos ||
       unbound.find(L"\"failed_checks\":[]")==std::wstring::npos ||
       unbound.find(L"\"bind_snapshot\":null")==std::wstring::npos ||
       unbound.find(L"\"finalize_before\":null")==std::wstring::npos || unbound.find(L"\"finalize_after\":null")==std::wstring::npos){
        std::cerr<<"Uncaptured diagnostics must remain explicitly absent\n";return 1;
    }
    wchar_t small[2]={L'!',L'!'};
    if(getRecording(small,2)!=recordSize || small[1]!=0){std::cerr<<"Recording JSON truncation unsafe\n";return 1;}
    if(!initialize || !getStatus || initialize(argv[2])!=0 || initialize(argv[2])!=0){ std::cerr<<"Missing host was not rejected\n"; return 1; }
    if(previewGuardReady()!=0){std::cerr<<"Failed initialization must not authorize the preview guard capability\n";return 1;}
    if(prepare(60.0f,reason,128)!=0 || bind(reinterpret_cast<void*>(1))!=0){std::cerr<<"Failed initialization must not authorize sampling/owner\n";return 1;}
    const int required=getStatus(nullptr,0);
    if(required<=1 || required>32768){ std::cerr<<"Invalid status capacity contract\n"; return 1; }
    std::vector<wchar_t> text(static_cast<std::size_t>(required));
    if(getStatus(text.data(),required)!=required || text.back()!=L'\0' || std::wstring(text.data()).find(L"not loaded")==std::wstring::npos){ std::cerr<<"Missing host diagnosis was not preserved\n"; return 1; }
    wchar_t truncated[5]={L'!',L'!',L'!',L'!',L'!'};
    if(getStatus(truncated,5)!=required || truncated[4]!=L'\0'){ std::cerr<<"Truncated status not NUL terminated\n"; return 1; }
    std::cout<<"PASS: missing host stays disabled; status, readiness and preparation ABI are bounded; invalid FPS and disabled sampling/owner are rejected\n";
    // No unload path is exercised; the process owns the DLL for its lifetime.
    return 0;
}
