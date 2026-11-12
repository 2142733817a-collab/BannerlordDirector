#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <Windows.h>
#include <TlHelp32.h>
#include <bcrypt.h>
#include <intrin.h>
#include <algorithm>
#include <array>
#include <atomic>
#include <charconv>
#include <cmath>
#include <cstdint>
#include <cstring>
#include <mutex>
#include <stdexcept>
#include <string>
#include <vector>
#include "ReplayPatchPolicy.h"
#pragma comment(lib, "bcrypt.lib")
#pragma comment(lib, "user32.lib")

// No DllMain work, no disk patches, no shutdown/unload export. Successful
// installation pins this DLL and the two host modules until process exit.
namespace bar {
using QFlagLocation = const char* (__cdecl*)(const char*);
using AddClip = void (__fastcall*)(void*);
using StopRecording = void (__fastcall*)(void*);
using ReplayUpdate = void (__fastcall*)(void*,float);
StopRecording originalStop{};
ReplayUpdate originalReplayUpdate{};
std::mutex lifecycle;
std::wstring status=L"Not initialized";
std::wstring logPath;
std::atomic<bool> active{false};
std::atomic<std::uint64_t> fixedSlots{0}, blockedClips{0};
std::atomic<DWORD> replayEditorConstructorThread{0};
std::atomic<bool> replayEditorThreadConflict{false};
std::atomic<std::uint64_t> replayEditorGeneration{0};
bool attempted=false;
std::uintptr_t nativeBase{};
QFlagLocation originalQFlag{};
AddClip originalAddClip{};
void* guardStub{};
void* finalizeStub{};
void* replayUpdateStub{};
static_assert(sizeof(void*)==8, "Only Windows x64 is supported");

bool ReadAt(std::uintptr_t address, void* output, std::size_t count) noexcept {
    SIZE_T read{};
    return address && count && address <= UINTPTR_MAX-count &&
        ReadProcessMemory(GetCurrentProcess(),reinterpret_cast<const void*>(address),output,count,&read) && read==count;
}
template<class T> bool ReadValue(std::uintptr_t address,T& value) noexcept { return ReadAt(address,&value,sizeof(value)); }
template<class T,std::size_t N> bool CheckBytes(std::uintptr_t rva,const std::array<T,N>& expected) noexcept {
    std::array<T,N> actual{};
    return ReadAt(nativeBase+rva,actual.data(),sizeof(actual)) && actual==expected;
}
template<std::size_t N> bool CheckString(std::uintptr_t rva,const char(&expected)[N]) noexcept {
    std::array<char,N> actual{};
    return ReadAt(nativeBase+rva,actual.data(),N) && std::memcmp(actual.data(),expected,N)==0;
}
void Log(const std::wstring& message) noexcept {
    try {
        if(logPath.empty()) return;
        SYSTEMTIME now{}; GetLocalTime(&now);
        wchar_t prefix[96]{};
        swprintf_s(prefix,L"%04u-%02u-%02u %02u:%02u:%02u.%03u [native pid=%lu tid=%lu] ",
            now.wYear,now.wMonth,now.wDay,now.wHour,now.wMinute,now.wSecond,now.wMilliseconds,
            GetCurrentProcessId(),GetCurrentThreadId());
        const auto text=std::wstring(prefix)+message+L"\r\n";
        const int size=WideCharToMultiByte(CP_UTF8,WC_ERR_INVALID_CHARS,text.data(),static_cast<int>(text.size()),nullptr,0,nullptr,nullptr);
        if(size<=0 || size>32768) return;
        std::vector<char> bytes(static_cast<std::size_t>(size));
        if(WideCharToMultiByte(CP_UTF8,WC_ERR_INVALID_CHARS,text.data(),static_cast<int>(text.size()),bytes.data(),size,nullptr,nullptr)!=size) return;
        HANDLE file=CreateFileW(logPath.c_str(),FILE_APPEND_DATA,FILE_SHARE_READ|FILE_SHARE_WRITE|FILE_SHARE_DELETE,
            nullptr,OPEN_ALWAYS,FILE_ATTRIBUTE_NORMAL,nullptr);
        if(file==INVALID_HANDLE_VALUE) return;
        DWORD written{}; WriteFile(file,bytes.data(),static_cast<DWORD>(bytes.size()),&written,nullptr); CloseHandle(file);
    } catch(...) {}
}
struct Handle {
    HANDLE value{INVALID_HANDLE_VALUE};
    ~Handle(){ if(value && value!=INVALID_HANDLE_VALUE) CloseHandle(value); }
    Handle()=default; Handle(const Handle&)=delete; Handle& operator=(const Handle&)=delete;
};
struct HashContext {
    BCRYPT_ALG_HANDLE algorithm{}; BCRYPT_HASH_HANDLE hash{};
    std::vector<std::uint8_t> object;
    ~HashContext(){ if(hash) BCryptDestroyHash(hash); if(algorithm) BCryptCloseAlgorithmProvider(algorithm,0); }
};
void Require(bool ok,const char* text){ if(!ok) throw std::runtime_error(text); }
std::wstring ErrorText(const std::exception& exception) {
    const char* source=exception.what();
    const int length=MultiByteToWideChar(CP_UTF8,0,source,-1,nullptr,0);
    if(length<=1) return L"Unspecified initialization error";
    std::wstring result(static_cast<std::size_t>(length),L'\0');
    MultiByteToWideChar(CP_UTF8,0,source,-1,result.data(),length); result.resize(length-1); return result;
}
#include "RecordingOwner.inl"

std::string HashNativeFile(HMODULE module) {
    std::vector<wchar_t> path(32768);
    const DWORD length=GetModuleFileNameW(module,path.data(),static_cast<DWORD>(path.size()));
    Require(length && length<path.size(),"Cannot resolve the loaded Native DLL file");
    Handle file;
    // Deny concurrent writes while fingerprinting; the game image is untouched.
    file.value=CreateFileW(path.data(),GENERIC_READ,FILE_SHARE_READ|FILE_SHARE_DELETE,nullptr,OPEN_EXISTING,
        FILE_ATTRIBUTE_NORMAL|FILE_FLAG_SEQUENTIAL_SCAN,nullptr);
    Require(file.value!=INVALID_HANDLE_VALUE,"Cannot open Native DLL for fingerprinting");
    LARGE_INTEGER size{};
    Require(GetFileSizeEx(file.value,&size) && size.QuadPart==NativeFileSize,"Unsupported Native DLL file size");
    HashContext context;
    Require(BCryptOpenAlgorithmProvider(&context.algorithm,BCRYPT_SHA256_ALGORITHM,nullptr,0)>=0,"SHA256 provider unavailable");
    DWORD objectBytes{},received{};
    Require(BCryptGetProperty(context.algorithm,BCRYPT_OBJECT_LENGTH,reinterpret_cast<PUCHAR>(&objectBytes),sizeof(objectBytes),&received,0)>=0,
        "Cannot query SHA256 context");
    context.object.resize(objectBytes);
    Require(BCryptCreateHash(context.algorithm,&context.hash,context.object.data(),objectBytes,nullptr,0,0)>=0,"Cannot create SHA256 context");
    std::array<std::uint8_t,65536> buffer{};
    std::uint64_t total{};
    for(;;){
        DWORD count{}; Require(ReadFile(file.value,buffer.data(),static_cast<DWORD>(buffer.size()),&count,nullptr)!=FALSE,"Native DLL fingerprint read failed");
        if(!count) break;
        total+=count;
        Require(BCryptHashData(context.hash,buffer.data(),count,0)>=0,"SHA256 update failed");
    }
    Require(total==NativeFileSize,"Native DLL size changed while fingerprinting");
    std::array<std::uint8_t,32> digest{};
    Require(BCryptFinishHash(context.hash,digest.data(),static_cast<ULONG>(digest.size()),0)>=0,"SHA256 finish failed");
    constexpr char hex[]="0123456789abcdef";
    std::string output(64,'0');
    for(std::size_t i=0;i<digest.size();++i){ output[i*2]=hex[digest[i]>>4]; output[i*2+1]=hex[digest[i]&15]; }
    return output;
}
void VerifyNative(HMODULE module) {
    nativeBase=reinterpret_cast<std::uintptr_t>(module);
    IMAGE_DOS_HEADER dos{}; IMAGE_NT_HEADERS64 nt{};
    Require(ReadValue(nativeBase,dos) && dos.e_magic==IMAGE_DOS_SIGNATURE && dos.e_lfanew>0 && dos.e_lfanew<4096,"Invalid Native PE DOS header");
    Require(ReadValue(nativeBase+dos.e_lfanew,nt) && nt.Signature==IMAGE_NT_SIGNATURE,"Invalid Native PE header");
    Require(FingerprintMetadata(nt.FileHeader.Machine,nt.OptionalHeader.Magic,nt.FileHeader.TimeDateStamp,
        nt.OptionalHeader.SizeOfImage,NativeFileSize),"Unsupported Native DLL PE fingerprint");
    const auto digest=HashNativeFile(module);
    Require(FingerprintDigest(digest.data(),digest.size()),"Unsupported Native DLL SHA256 (requires 1.4.8.119303 verified image)");
    Require(CheckBytes(AddClipRva,AddClipPrologue) && CheckBytes(0xEA554F,FrameReads) && CheckBytes(0xEA5B42,SceneRead),
        "Native AddClip code/field reads differ from the verified image");
    Require(CheckBytes(0xEA0BB1,SlotCalls) && CheckString(SlotLiteralRva,BadSlot) && CheckString(0x1479660,OriginalSignal),
        "Native Qt signature construction differs from the verified image");
    Require(CheckBytes(0x1373BD0+(14+34*5)*4,KeyframeMetaRow) && CheckBytes(0x1373BD0+299*4,KeyframeMetaTypes),
        "Native keyframe slot metadata differs from four-float method");
    for(const auto& site:CodeSites) Require(CheckBytes(site.blockRva,site.expected),"Native audited caller bytes are already modified");
    Require(CheckBytes(0x60B80E,RecordingStartStateRead) && CheckBytes(0xEA32D1,ReplayManagerOwnership),"Native recording-readiness ownership/state bytes differ");
    Require(CheckBytes(0xEA51DC,RecordingRateWriter) && CheckBytes(0xB23569,RecordingRateSampler) &&
        CheckBytes(0x60B843,RecordingStartReset) && CheckBytes(0x616C05,RecordingAccumulatorReset),
        "Native sampling-rate writer/sampler/reset bytes differ");
    Require(CheckBytes(0x619C50,WriterPrologue),"Native phase-2 ABI bytes differ: WriterPrologue");
    Require(CheckBytes(0x619FD9,WriterResultCtor),"Native phase-2 ABI bytes differ: WriterResultCtor");
    Require(CheckBytes(0xE09FF3,StringCopyInit),"Native phase-2 ABI bytes differ: StringCopyInit");
    Require(CheckBytes(0x37185F,StringRelease),"Native phase-2 ABI bytes differ: StringRelease");
    Require(CheckBytes(0xE098C0,AllocatorFreePrologue),"Native phase-2 ABI bytes differ: AllocatorFreePrologue");
    Require(CheckBytes(0xBC83E9,StopFlag),"Native phase-2 ABI bytes differ: StopFlag");
    Require(CheckBytes(0xBC8453,StopFlush),"Native phase-2 ABI bytes differ: StopFlush");
    Require(CheckBytes(0xBC854D,StopState),"Native phase-2 ABI bytes differ: StopState");
    Require(CheckBytes(0x29DDA6,ManagerGetter),"Native phase-2 ABI bytes differ: ManagerGetter");

}

__declspec(noinline) const char* __cdecl GuardQFlagLocation(const char* value) noexcept {
    if(IsSlotRewrite(nativeBase,reinterpret_cast<std::uintptr_t>(_ReturnAddress()),reinterpret_cast<std::uintptr_t>(value))){
        // This exact call is in ReplayEditor construction. A startup-thread
        // guess is insufficient authority to mutate that editor's manager.
        DWORD observed=0;
        const auto current=GetCurrentThreadId();
        replayEditorGeneration.fetch_add(1,std::memory_order_acq_rel);
        if(!replayEditorConstructorThread.compare_exchange_strong(observed,current,std::memory_order_acq_rel) && observed!=current)
            replayEditorThreadConflict.store(true,std::memory_order_release);
        fixedSlots.fetch_add(1,std::memory_order_relaxed);
        Log(L"Corrected ReplayEditor keyframe receiver signature to four float parameters; five-parameter signal retained");
        return originalQFlag(FixedSlot);
    }
    return originalQFlag(value);
}
ReplaySnapshot Snapshot(void* editor) noexcept {
    ReplaySnapshot value;
    const auto address=reinterpret_cast<std::uintptr_t>(editor);
    if(!address || address>UINTPTR_MAX-0xF38) return value;
    value.readable=ReadValue(address,value.vtable) && ReadValue(address+0xF30,value.scene) &&
        ReadValue(address+0xDA8,value.start) && ReadValue(address+0xDB8,value.endExclusive);
    // A nonzero dangling scene is also rejected without dereferencing it here.
    if(value.readable && value.scene){ std::uintptr_t first{}; value.readable=ReadValue(value.scene,first); }
    return value;
}
__declspec(noinline) void __fastcall GuardAddClip(void* editor) {
    static thread_local bool notifying=false;
    ReplayDecision decision=ReplayDecision::Unreadable;
    try {
        const auto frame=Snapshot(editor);
        decision=EvaluateReplay(frame,nativeBase);
        if(decision==ReplayDecision::Allow){ /* Call the unchanged function outside this guard's exception handler. */ }
        else {
        blockedClips.fetch_add(1,std::memory_order_relaxed);
        Log(L"Blocked AddClip before original function: reason="+std::to_wstring(static_cast<int>(decision))+
            L" start="+std::to_wstring(frame.start)+L" endExclusive="+std::to_wstring(frame.endExclusive)+
            L" scenePresent="+std::to_wstring(frame.scene!=0));
        if(notifying) return;
        notifying=true;
        const wchar_t* message=decision==ReplayDecision::MissingScene
            ? L"无法添加片段：回放场景尚未载入。\n\n请先打开包含有效场景缓存的 .REP 回放，或完成有效 .rec 的转换，并确认有可播放的帧范围。\nNew 和 Camera Display 不会自动录制当前场景。"
            : decision==ReplayDecision::InvalidFrames
            ? L"无法添加片段：回放帧范围为空、无效或不足两帧。\n\n请先载入有效回放数据并确认帧范围。当前操作已在修改片段列表前停止。"
            : L"无法添加片段：无法安全读取已验证的回放编辑器数据。\n\n当前操作已在修改片段列表前停止。请查看 BannerlordAnimationRender 日志。";
        MessageBoxW(GetActiveWindow(),message,L"Bannerlord Animation Render",MB_OK|MB_ICONWARNING|MB_TASKMODAL);
        notifying=false;
        }
    } catch(...) { notifying=false; Log(L"Blocked AddClip after guard exception; original function not invoked"); return; }
    if(decision==ReplayDecision::Allow) originalAddClip(editor);
}
#include "EditorCameraBridge.inl"

__declspec(noinline) void __fastcall GuardReplayUpdate(void* editor,float dt) {
    bool suspend=false;
    try { suspend=ShouldSuspendOwnedReplayUpdate(editor); }
    catch(...) { Log(L"Recording preview ownership check failed; original ReplayEditor update retained"); }
    if(suspend){
        if(deferredReplayUpdates.fetch_add(1,std::memory_order_relaxed)==0)
            Log(L"Deferred ReplayEditor periodic playback update for owned recording/cache lease; native sampler remains unchanged; load a valid replay to resume preview");
        return;
    }
    // Keep the original ABI and exception behavior. This is outside our lookup
    // handler: engine errors on ordinary playback must not be swallowed.
    originalReplayUpdate(editor,dt);
}

// The original Native AddClip remains intact. Both verified in-image callers
// call an RX stub, which jumps to GuardAddClip with the original return address.
// No displaced prologue, guessed Qt object ABI, or dynamically copied unwind
// information is needed. External plugins calling the RVA directly are outside
// this limited guard's supported scope.
void* AllocateGuardStub(void* targetAddress) {
    SYSTEM_INFO info{}; GetSystemInfo(&info);
    const auto granularity=static_cast<std::uintptr_t>(info.dwAllocationGranularity);
    const auto lower=(std::max)(reinterpret_cast<std::uintptr_t>(info.lpMinimumApplicationAddress),nativeBase+0xEA39C7+5-0x7FFFFFFFULL);
    const auto upper=(std::min)(reinterpret_cast<std::uintptr_t>(info.lpMaximumApplicationAddress),nativeBase+FinalizeSite.callRva+5+0x7FFFFFFFULL);
    auto cursor=(lower+granularity-1)&~(granularity-1);
    while(cursor<upper){
        MEMORY_BASIC_INFORMATION region{};
        if(!VirtualQuery(reinterpret_cast<void*>(cursor),&region,sizeof(region))) break;
        const auto regionBase=reinterpret_cast<std::uintptr_t>(region.BaseAddress);
        const auto regionEnd=regionBase+region.RegionSize;
        if(region.State==MEM_FREE){
            const auto candidate=((std::max)(cursor,regionBase)+granularity-1)&~(granularity-1);
            if(candidate<upper && candidate+4096<=regionEnd){
                void* block=VirtualAlloc(reinterpret_cast<void*>(candidate),4096,MEM_RESERVE|MEM_COMMIT,PAGE_READWRITE);
                if(block){
                    std::array<std::uint8_t,12> jump{{0x48,0xB8,0,0,0,0,0,0,0,0,0xFF,0xE0}};
                    const auto target=reinterpret_cast<std::uintptr_t>(targetAddress);
                    std::memcpy(jump.data()+2,&target,8); std::memcpy(block,jump.data(),jump.size());
                    DWORD previous{};
                    if(VirtualProtect(block,4096,PAGE_EXECUTE_READ,&previous) && FlushInstructionCache(GetCurrentProcess(),block,jump.size())) return block;
                    VirtualFree(block,0,MEM_RELEASE); return nullptr;
                }
            }
        }
        if(regionEnd<=cursor || regionEnd>upper) break;
        cursor=(regionEnd+granularity-1)&~(granularity-1);
    }
    return nullptr;
}
struct FrozenThreads {
    struct Entry{ DWORD id{}; HANDLE handle{}; bool suspended{}; };
    std::array<Entry,1024> entries{}; std::size_t count{};
    ~FrozenThreads(){ Resume(); for(std::size_t i=0;i<count;++i) if(entries[i].handle) CloseHandle(entries[i].handle); }
    void Resume() noexcept { for(std::size_t i=0;i<count;++i) if(entries[i].suspended){ ResumeThread(entries[i].handle); entries[i].suspended=false; } }
    bool Prepare() noexcept {
        Handle snapshot; snapshot.value=CreateToolhelp32Snapshot(TH32CS_SNAPTHREAD,0);
        if(snapshot.value==INVALID_HANDLE_VALUE) return false;
        THREADENTRY32 thread{}; thread.dwSize=sizeof(thread);
        if(!Thread32First(snapshot.value,&thread)) return false;
        do {
            if(thread.th32OwnerProcessID!=GetCurrentProcessId() || thread.th32ThreadID==GetCurrentThreadId()) continue;
            if(count==entries.size()) return false;
            auto& entry=entries[count++]; entry.id=thread.th32ThreadID;
            entry.handle=OpenThread(THREAD_SUSPEND_RESUME|THREAD_GET_CONTEXT|THREAD_QUERY_INFORMATION|SYNCHRONIZE,FALSE,entry.id);
            if(!entry.handle) return false;
        } while(Thread32Next(snapshot.value,&thread));
        return GetLastError()==ERROR_NO_MORE_FILES;
    }
    bool SuspendAndCheck() noexcept {
        for(std::size_t i=0;i<count;++i){
            auto& entry=entries[i];
            if(WaitForSingleObject(entry.handle,0)==WAIT_OBJECT_0) continue;
            if(SuspendThread(entry.handle)==static_cast<DWORD>(-1)) return false;
            entry.suspended=true;
            CONTEXT context{}; context.ContextFlags=CONTEXT_CONTROL;
            if(!GetThreadContext(entry.handle,&context)) return false;
            for(const auto& site:CodeSites) if(context.Rip>=nativeBase+site.blockRva && context.Rip<nativeBase+site.blockRva+16) return false;
        }
        return true;
    }
};
struct PageProtection {
    void* address{}; std::size_t length{}; DWORD original{}; bool changed{};
    bool Make(DWORD protection) noexcept { changed=VirtualProtect(address,length,protection,&original)!=FALSE; return changed; }
    bool Restore() noexcept { if(!changed) return true; DWORD ignored{}; const bool ok=VirtualProtect(address,length,original,&ignored)!=FALSE; if(ok) changed=false; return ok; }
    ~PageProtection(){ Restore(); }
};
struct alignas(16) Pair128 { LONG64 low{},high{}; };
bool ExchangeBlock(std::uintptr_t address,const std::array<std::uint8_t,16>& desired,
                   const std::array<std::uint8_t,16>& expected) noexcept {
    Pair128 want{},compare{}; std::memcpy(&want,desired.data(),16); std::memcpy(&compare,expected.data(),16);
    return InterlockedCompareExchange128(reinterpret_cast<volatile LONG64*>(address),want.high,want.low,&compare.low)!=0;
}
void PinModule(std::uintptr_t address) {
    HMODULE pinned{};
    Require(GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_PIN,
        reinterpret_cast<const wchar_t*>(address),&pinned)!=FALSE,"Cannot pin hook/host module until process exit");
}
void Install() {
    Require(IsProcessorFeaturePresent(PF_COMPARE_EXCHANGE128)!=FALSE,"Atomic 16-byte patching is unavailable on this CPU");
    guardStub=AllocateGuardStub(reinterpret_cast<void*>(&GuardAddClip)); Require(guardStub!=nullptr,"Cannot allocate an executable guard within CALL range");
    finalizeStub=AllocateGuardStub(reinterpret_cast<void*>(&GuardFinalizeRecording)); Require(finalizeStub!=nullptr,"Cannot allocate a finalization guard within CALL range");
    replayUpdateStub=AllocateGuardStub(reinterpret_cast<void*>(&GuardReplayUpdate)); Require(replayUpdateStub!=nullptr,"Cannot allocate a ReplayEditor update guard within CALL range");
    const std::array<void*,CodeSites.size()> stubs{{guardStub,guardStub,finalizeStub,replayUpdateStub}};
    std::array<std::array<std::uint8_t,16>,CodeSites.size()> desired{};
    for(std::size_t i=0;i<CodeSites.size();++i)
        Require(EncodeAuditedCall(CodeSites[i],CodeTargets[i],nativeBase,
            reinterpret_cast<std::uintptr_t>(stubs[i]),CodeSites[i].expected,desired[i]),"Cannot encode audited guard branch");
    FrozenThreads threads;
    Require(threads.Prepare(),"Cannot inventory process threads for safe hook installation");
    std::array<PageProtection,CodeSites.size()+1> pages{};
    pages[0].address=reinterpret_cast<void*>(nativeBase+QFlagIatRva); pages[0].length=sizeof(void*);
    for(std::size_t i=0;i<CodeSites.size();++i){ pages[i+1].address=reinterpret_cast<void*>(nativeBase+CodeSites[i].blockRva); pages[i+1].length=16; }
    Require(pages[0].Make(PAGE_READWRITE),"Cannot make verified import page writable");
    for(std::size_t i=1;i<pages.size();++i)
        Require(pages[i].Make(PAGE_EXECUTE_READWRITE),"Cannot make verified hook pages writable");
    const bool paused=threads.SuspendAndCheck();
    bool iatChanged=false; std::array<bool,CodeSites.size()> changed{};
    bool success=paused;
    if(success){
        auto* slot=reinterpret_cast<void* volatile*>(nativeBase+QFlagIatRva);
        iatChanged=InterlockedCompareExchangePointer(slot,reinterpret_cast<void*>(&GuardQFlagLocation),reinterpret_cast<void*>(originalQFlag))==reinterpret_cast<void*>(originalQFlag);
        success=iatChanged;
        for(std::size_t i=0;i<CodeSites.size() && success;++i){
            changed[i]=ExchangeBlock(nativeBase+CodeSites[i].blockRva,desired[i],CodeSites[i].expected); success=changed[i];
        }
    }
    if(!success){
        for(std::size_t i=CodeSites.size();i-->0;) if(changed[i]) ExchangeBlock(nativeBase+CodeSites[i].blockRva,CodeSites[i].expected,desired[i]);
        if(iatChanged) InterlockedCompareExchangePointer(reinterpret_cast<void* volatile*>(nativeBase+QFlagIatRva),reinterpret_cast<void*>(originalQFlag),reinterpret_cast<void*>(&GuardQFlagLocation));
    }
    const bool flushed=FlushInstructionCache(GetCurrentProcess(),nullptr,0)!=FALSE;
    bool restored=true; for(auto& page:pages) if(!page.Restore()) restored=false;
    active.store(success && flushed && restored,std::memory_order_release);
    threads.Resume();
    // Nothing above while threads were paused takes CRT locks, allocates, logs,
    // or calls Qt. All hook/stub code remains resident even on partial failure.
    Require(success,"Hook transaction rejected (thread at patch site or bytes/import changed)");
    Require(flushed && restored,"Hook installed but cache flush/page protection restoration failed; module retained");
}
int Initialize(const wchar_t* path) {
    std::lock_guard<std::mutex> lock(lifecycle);
    if(attempted) return active.load(std::memory_order_acquire)?1:0;
    attempted=true;
    try {
        Require(path && *path && wcsnlen_s(path,32768)<32768,"A valid absolute log file path is required");
        Require((path[0]==L'\\' && path[1]==L'\\') || (wcslen(path)>3 && path[1]==L':' && (path[2]==L'\\' || path[2]==L'/')),"Log file path must be absolute");
        logPath=path;
        Handle probe; probe.value=CreateFileW(path,FILE_APPEND_DATA,FILE_SHARE_READ|FILE_SHARE_WRITE|FILE_SHARE_DELETE,nullptr,OPEN_ALWAYS,FILE_ATTRIBUTE_NORMAL,nullptr);
        Require(probe.value!=INVALID_HANDLE_VALUE,"Cannot open the native diagnostic log");
        Log(L"Initialization requested; supported build 1.4.8.119303; full SHA256 and loaded-code validation required");
        HMODULE native=GetModuleHandleW(L"TaleWorlds.Native.dll");
        HMODULE core=GetModuleHandleW(L"Qt5Core.dll");
        Require(native && core,"Native/Qt5Core host modules are not loaded");
        VerifyNative(native);
        Require(ValidateEditorCameraBridge(),"Current editor camera ABI validation failed");
        originalQFlag=reinterpret_cast<QFlagLocation>(GetProcAddress(core,"?qFlagLocation@@YAPEBDPEBD@Z"));
        void* imported{};
        Require(originalQFlag && ReadValue(nativeBase+QFlagIatRva,imported) && imported==reinterpret_cast<void*>(originalQFlag),"Native qFlagLocation import is missing or already hooked");
        originalAddClip=reinterpret_cast<AddClip>(nativeBase+AddClipRva);
        originalStop=reinterpret_cast<StopRecording>(nativeBase+StopRecordingRva);
        originalReplayUpdate=reinterpret_cast<ReplayUpdate>(nativeBase+ReplayUpdateRva);
        PinModule(reinterpret_cast<std::uintptr_t>(&Initialize)); PinModule(nativeBase); PinModule(reinterpret_cast<std::uintptr_t>(core));
        Install();
        status=L"Active: verified 1.4.8.119303; four-float ReplayEditor slot and both known AddClip callers guarded; owned recording defers periodic playback update; explicit-owner finalization cache save enabled";
        Log(status); return 1;
    } catch(const std::exception& exception){ status=L"Disabled: "+ErrorText(exception); Log(status); return 0; }
    catch(...){ status=L"Disabled: unexpected initialization failure"; Log(status); return 0; }
}
int GetStatus(wchar_t* output,int capacity) {
    std::lock_guard<std::mutex> lock(lifecycle);
    const auto text=status+L"; correctedSlots="+std::to_wstring(fixedSlots.load())+L"; blockedAddClip="+std::to_wstring(blockedClips.load())+
        L"; deferredReplayUpdates="+std::to_wstring(deferredReplayUpdates.load());
    const int required=static_cast<int>(text.size()+1);
    if(output && capacity>0){ const auto count=(std::min)(text.size(),static_cast<std::size_t>(capacity-1)); std::memcpy(output,text.data(),count*sizeof(wchar_t)); output[count]=L'\0'; }
    return required;
}
} // namespace bar
extern "C" __declspec(dllexport) int __cdecl BAR_Initialize(const wchar_t* logPath) noexcept { try { return bar::Initialize(logPath); } catch(...) { return 0; } }
extern "C" __declspec(dllexport) int __cdecl BAR_GetStatus(wchar_t* output,int capacity) noexcept { try { return bar::GetStatus(output,capacity); } catch(...) { return 0; } }
extern "C" __declspec(dllexport) int __cdecl BAR_RecordingPreviewGuardReady() noexcept {
    return bar::active.load(std::memory_order_acquire) && bar::originalReplayUpdate!=nullptr?1:0;
}
extern "C" __declspec(dllexport) int __cdecl Initialize(const wchar_t* logPath) noexcept { return BAR_Initialize(logPath); }
extern "C" __declspec(dllexport) int __cdecl GetStatus(wchar_t* output,int capacity) noexcept { return BAR_GetStatus(output,capacity); }

extern "C" __declspec(dllexport) int __cdecl BAR_BindRecordingOwner(void* mission) noexcept {
    try { return bar::BindRecordingOwner(mission); } catch(const std::exception& e) { bar::Log(L"Recording bind rejected: "+bar::ErrorText(e)); return 0; } catch(...) { return 0; }
}
extern "C" __declspec(dllexport) int __cdecl BAR_CancelRecordingOwner(void* mission) noexcept {
    try { return bar::CancelRecordingOwner(mission); } catch(...) { return 0; }
}
extern "C" __declspec(dllexport) int __cdecl BAR_GetRecordingResult(wchar_t* output,int capacity) noexcept {
    try { return bar::GetRecordingResult(output,capacity); } catch(...) { return 0; }
}

extern "C" __declspec(dllexport) int __cdecl BAR_CheckRecordingReady(wchar_t* reason,int capacity) noexcept {
    try { return bar::CheckRecordingReady(reason,capacity); }
    catch(...) {
        if(reason && capacity>0){constexpr wchar_t text[]=L"录制前置检查失败，暂不能录制。";
            const auto count=(std::min)(std::size(text)-1,static_cast<std::size_t>(capacity-1));
            std::memcpy(reason,text,count*sizeof(wchar_t)); reason[count]=0;}
        return 0;
    }
}

extern "C" __declspec(dllexport) int __cdecl BAR_PrepareRecording(float fps,wchar_t* reason,int capacity) noexcept {
    try { return bar::PrepareRecording(fps,reason,capacity); }
    catch(const std::exception& e) { bar::Log(L"Recording sampling configuration rejected: "+bar::ErrorText(e)); }
    catch(...) { bar::Log(L"Recording sampling configuration rejected: unexpected failure"); }
    bar::CopyRecordingReason(L"原生录制帧率配置失败，暂不能录制；请查看日志。",reason,capacity);
    return 0;
}
