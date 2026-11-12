// A standalone fresh-process test. Including the implementation exposes only
// formatting and bounded sampling writer helpers to this translation unit.
// No initialization/game call is made. Memory writes below target only pages
// allocated by this fresh test process; no game module, window or hook is loaded.
#include "../../Source/Native/BannerlordAnimationRenderNative.cpp"
#include <cstdlib>
#include <iostream>
namespace {
void Check(bool condition,const char* name) {
    if(!condition){std::cerr<<"FAIL: "<<name<<'\n';std::exit(1);}
}
struct LocalPages {
    std::uint8_t* bytes;
    explicit LocalPages(std::size_t size):bytes(static_cast<std::uint8_t*>(VirtualAlloc(nullptr,size,MEM_COMMIT|MEM_RESERVE,PAGE_READWRITE))) {
        Check(bytes!=nullptr,"allocate isolated fake-host pages");
    }
    ~LocalPages(){VirtualFree(bytes,0,MEM_RELEASE);}
    LocalPages(const LocalPages&)=delete;
    LocalPages& operator=(const LocalPages&)=delete;
    std::uintptr_t address() const {return reinterpret_cast<std::uintptr_t>(bytes);}
};
template<class T> void Store(std::uintptr_t address,T value){std::memcpy(reinterpret_cast<void*>(address),&value,sizeof(value));}
std::uint32_t originalUpdateCalls{},originalDtBits{};
void* originalEditorArgument{};
bool throwOriginalUpdate{};
void __fastcall CaptureOriginalUpdate(void* editor,float dt) {
    ++originalUpdateCalls;originalEditorArgument=editor;std::memcpy(&originalDtBits,&dt,sizeof(dt));
    if(throwOriginalUpdate) throw std::runtime_error("original replay-update sentinel");
}
void TestOwnedReplayUpdate() {
    using namespace bar;
    Check(!active.load() && nativeBase==0 && !recordingPreviewLease.valid && logPath.empty(),
          "fake-host regression begins before any native initialization or hook");
    LocalPages image(0x18E0000),enginePages(0x1000),applicationPages(0x1000),editorPages(0x2000),missionPages(0x106D000);
    const auto engine=enginePages.address(),app=applicationPages.address(),editor=editorPages.address();
    const auto manager=editor+0xC58,mission=missionPages.address(),scene=engine+0xA00,fileObject=engine+0x800;
    const DWORD thread=GetCurrentThreadId();
    const auto previousState=recordingState,previousError=recordingError;
    const auto previousSampling=recordingSampling;
    const auto previousOriginal=originalReplayUpdate;
    constexpr std::uint64_t generation=7;
    nativeBase=image.address();originalReplayUpdate=&CaptureOriginalUpdate;
    // Invalid Win32 drive syntax guarantees CancelRecordingOwner's report/log
    // attempts cannot create a test artifact or touch a game/user path.
    logPath=L"?:\\BannerlordAnimationRenderGuardTest";
    Store(nativeBase+EngineGlobalRva,engine);Store(nativeBase+EditorApplicationGlobalRva,app);
    Store(engine+0x450,manager);Store(engine+0x290,0.03125f);Store(app+0x78,editor);
    Store(editor,nativeBase+EditorVtableRva);Store(manager+0x2D8,scene);Store(manager+0x200,fileObject);
    Store(fileObject+8,engine+0xB00);Store(mission+0x18,scene);Store(mission+0x106C618,std::uint8_t{1});
    Store(manager+0x138,60.0f);Store(manager+0x13C,1.0f/60.0f);Store(manager+0x160,std::uint64_t{1});
    const auto resetLease=[&](){
        active.store(true);replayEditorConstructorThread.store(thread);replayEditorThreadConflict.store(false);
        replayEditorGeneration.store(generation);
        recordingOwner={mission,manager,scene,thread};recordingState=L"bound";
        recordingPreviewLease={true,recordingOwner,engine,editor,generation};
        recordingSampling={};recordingSampling.valid=true;recordingSampling.engine=engine;
        recordingSampling.editor=editor;recordingSampling.manager=manager;recordingSampling.thread=thread;
        recordingSampling.editorGeneration=generation;recordingSampling.fps=60.0f;
        Store(manager+0x110,std::uint32_t{1});Store(nativeBase+0x1821D88,mission);
        Store(nativeBase+0x1821DB0,std::uint8_t{1});Store(mission+0x106C674,std::uint32_t{2});
        originalUpdateCalls=0;throwOriginalUpdate=false;
    };
    const auto forwarded=[&](void* argument,float dt,const char* name){
        const auto before=originalUpdateCalls;std::uint32_t expected{};std::memcpy(&expected,&dt,sizeof(dt));
        GuardReplayUpdate(argument,dt);
        Check(originalUpdateCalls==before+1 && originalEditorArgument==argument && originalDtBits==expected,name);
    };
    auto* editorArgument=reinterpret_cast<void*>(editor);
    resetLease();deferredReplayUpdates.store(0);
    const std::vector<std::uint8_t> editorBefore(editorPages.bytes,editorPages.bytes+0x2000);
    const std::vector<std::uint8_t> engineBefore(enginePages.bytes,enginePages.bytes+0x1000);
    Check(ShouldSuspendOwnedReplayUpdate(editorArgument),"fresh fake host proves exact live recording ownership through bounded reader");
    GuardReplayUpdate(editorArgument,0.03125f);
    Check(originalUpdateCalls==0 && deferredReplayUpdates.load()==1 &&
          std::memcmp(editorPages.bytes,editorBefore.data(),editorBefore.size())==0 &&
          std::memcmp(enginePages.bytes,engineBefore.data(),engineBefore.size())==0,
          "owned recording update is deferred without changing recorder sampler or engine pages");
    Check(CancelRecordingOwner(editorArgument)==0 && recordingOwner.mission==mission,
          "wrong mission cancellation cannot remove exact recording save ownership");
    Check(CancelRecordingOwner(reinterpret_cast<void*>(mission))==1 && recordingOwner.mission==0 &&
          recordingState==L"cancelled" && recordingPreviewLease.valid,
          "explicit cancel removes save permission while keeping the independently bound preview lease");
    GuardReplayUpdate(editorArgument,0.03125f);
    Check(originalUpdateCalls==0 && recordingOwner.mission==0 && recordingState==L"cancelled" && deferredReplayUpdates.load()==2,
          "canceled live recording remains protected without resurrecting serializer ownership");
    Store(manager+0x110,std::uint32_t{0});
    DWORD previousProtection{};
    Check(VirtualProtect(missionPages.bytes,0x106D000,PAGE_NOACCESS,&previousProtection)!=FALSE,
          "make ended fake mission entirely unavailable");
    GuardReplayUpdate(editorArgument,0.03125f);
    Check(originalUpdateCalls==0 && deferredReplayUpdates.load()==3,
          "owned idle cache remains protected when former mission pages are unavailable");
    Check(VirtualProtect(missionPages.bytes,0x106D000,PAGE_READWRITE,&previousProtection)!=FALSE,
          "restore isolated mission pages for remaining live-boundary tests");
    for(const auto state:{std::uint32_t{2},std::uint32_t{3}}){
        resetLease();Store(manager+0x110,state);
        forwarded(editorArgument,-0.0f,"native playback/render receives exactly one original call with pointer and signed-zero dt unchanged");
        Check(!recordingPreviewLease.valid,"verified playback/render transition releases retained cache lease");
        Store(manager+0x110,std::uint32_t{0});
        forwarded(editorArgument,0.03125f,"released lease never reappears merely because native state returns idle");
    }
    resetLease();recordingPreviewLease.valid=false;
    forwarded(editorArgument,0.03125f,"unowned state1 recorder passes through unchanged");
    resetLease();replayEditorGeneration.store(generation+1);
    forwarded(editorArgument,0.03125f,"same editor pointer from a new constructor generation passes through");
    resetLease();recordingSampling.valid=false;
    forwarded(editorArgument,0.03125f,"missing explicit sampler provenance passes through");
    resetLease();replayEditorConstructorThread.store(thread^0x80000000UL);
    forwarded(editorArgument,0.03125f,"different constructor thread passes through");
    resetLease();recordingPreviewLease.owner.thread=thread^0x80000000UL;
    forwarded(editorArgument,0.03125f,"different lease owner thread passes through");
    resetLease();replayEditorThreadConflict.store(true);
    forwarded(editorArgument,0.03125f,"conflicting constructor witnesses pass through");
    resetLease();Store(nativeBase+0x1821D88,mission+8);
    forwarded(editorArgument,0.03125f,"replaced current mission singleton passes through");
    resetLease();Store(nativeBase+0x1821DB0,std::uint8_t{0});
    forwarded(editorArgument,0.03125f,"uninitialized mission singleton passes through");
    resetLease();Store(mission+0x106C674,std::uint32_t{1});
    forwarded(editorArgument,0.03125f,"ending mission native lifecycle passes through");
    resetLease();Store(manager+0x110,std::uint32_t{2});
    forwarded(reinterpret_cast<void*>(editor+8),0.03125f,"foreign update object always receives its original pointer and dt");
    Check(recordingPreviewLease.valid,"foreign playback object cannot clear another object's valid lease");
    resetLease();active.store(false);
    const std::uint32_t nanBits=0x7FC01234;float opaqueDt{};std::memcpy(&opaqueDt,&nanBits,sizeof(opaqueDt));
    forwarded(editorArgument,opaqueDt,"inactive bridge preserves even opaque nonfinite float argument bits");
    throwOriginalUpdate=true;const auto beforeThrow=originalUpdateCalls;bool escaped=false;
    try {GuardReplayUpdate(editorArgument,0.03125f);}
    catch(const std::runtime_error& e){escaped=std::strcmp(e.what(),"original replay-update sentinel")==0;}
    Check(escaped && originalUpdateCalls==beforeThrow+1,
          "original engine-call exception escapes once and is never caught/retried by ownership guard");
    active.store(false);nativeBase=0;originalReplayUpdate=previousOriginal;logPath.clear();
    recordingOwner={};recordingPreviewLease={};recordingSampling=previousSampling;
    recordingState=previousState;recordingError=previousError;
    replayEditorConstructorThread.store(0);replayEditorThreadConflict.store(false);replayEditorGeneration.store(0);
    deferredReplayUpdates.store(0);throwOriginalUpdate=false;
    Check(!GetModuleHandleW(L"TaleWorlds.Native.dll") && !guardStub && !finalizeStub && !replayUpdateStub && !active.load(),
          "fake-host wrapper regression never loads game host or installs any hook");
}
}
int wmain() {
    using namespace bar;
    Check(!GetModuleHandleW(L"TaleWorlds.Native.dll"),"fresh process without game host");
    TestOwnedReplayUpdate();
    {
        SYSTEM_INFO system{}; GetSystemInfo(&system);
        const auto pageSize=static_cast<std::size_t>(system.dwPageSize);
        auto* memory=static_cast<std::uint8_t*>(VirtualAlloc(nullptr,pageSize,MEM_COMMIT|MEM_RESERVE,PAGE_READWRITE));
        Check(memory && pageSize>=0x200,"allocate an isolated fake-manager page");
        std::memset(memory,0xA5,pageSize);
        const auto manager=reinterpret_cast<std::uintptr_t>(memory);
        const SamplingRate original{0x7FC00000,0x7F800000}; // Preserve opaque old bits, including NaN/infinity.
        std::memcpy(memory+0x138,&original,sizeof(original));
        const std::vector<std::uint8_t> before(memory,memory+pageSize);
        SamplingRate requested,previous,observed;
        Check(MakeSamplingRate(60.0f,requested),"construct valid fake-page sampling request");
        Check(WriteSamplingRate(manager,requested,previous,observed) &&
              previous.fpsBits==original.fpsBits && previous.intervalBits==original.intervalBits &&
              observed.fpsBits==0x42700000 && observed.intervalBits==0x3C888889,
              "RW fake page atomically replaces both fields and reports exact old/new bits");
        for(std::size_t offset=0;offset<pageSize;++offset) if(offset<0x138 || offset>=0x140)
            Check(memory[offset]==before[offset],"sampling write changes no byte outside the audited pair");
        std::uint32_t neighborTime{},neighborAccumulator{};
        std::memcpy(&neighborTime,memory+0x140,sizeof(neighborTime));
        std::memcpy(&neighborAccumulator,memory+0x144,sizeof(neighborAccumulator));
        Check(neighborTime==0xA5A5A5A5 && neighborAccumulator==0xA5A5A5A5,
              "different time field140 and accumulator144 remain unchanged");
        const std::vector<std::uint8_t> configured(memory,memory+pageSize);
        Check(WriteSamplingRate(manager,requested,previous,observed) &&
              previous.fpsBits==requested.fpsBits && previous.intervalBits==requested.intervalBits,
              "repeating the same pair is a valid atomic no-op");
        Check(!WriteSamplingRate(manager+1,requested,previous,observed) &&
              std::memcmp(memory,configured.data(),pageSize)==0,"unaligned manager denied without any write");
        Check(!WriteSamplingRate(0,requested,previous,observed) &&
              !WriteSamplingRate(8,requested,previous,observed) &&
              !WriteSamplingRate(UINTPTR_MAX-0x100,requested,previous,observed) &&
              std::memcmp(memory,configured.data(),pageSize)==0,"null unmapped and overflowing pointers are denied");
        DWORD oldProtection{};
        Check(VirtualProtect(memory,pageSize,PAGE_READONLY,&oldProtection)!=FALSE,"protect fake page read-only");
        Check(!WriteSamplingRate(manager,requested,previous,observed) &&
              std::memcmp(memory,configured.data(),pageSize)==0,"read-only page refused without changing protection or bytes");
        MEMORY_BASIC_INFORMATION region{};
        Check(VirtualQuery(memory,&region,sizeof(region))==sizeof(region) && region.Protect==PAGE_READONLY,
              "writer does not make a read-only page writable");
        Check(VirtualProtect(memory,pageSize,PAGE_NOACCESS,&oldProtection)!=FALSE,"protect fake page no-access");
        Check(!WriteSamplingRate(manager,requested,previous,observed),"no-access page denied before direct CAS");
        Check(VirtualProtect(memory,pageSize,PAGE_READWRITE,&oldProtection)!=FALSE &&
              std::memcmp(memory,configured.data(),pageSize)==0,"no-access refusal preserved all bytes");
        Check(VirtualProtect(memory,pageSize,PAGE_READWRITE|PAGE_GUARD,&oldProtection)!=FALSE,"guard fake page");
        Check(!WriteSamplingRate(manager,requested,previous,observed) &&
              VirtualQuery(memory,&region,sizeof(region))==sizeof(region) && (region.Protect&PAGE_GUARD)!=0,
              "guard page is refused without consuming guard or executing CAS");
        Check(VirtualProtect(memory,pageSize,PAGE_READWRITE,&oldProtection)!=FALSE &&
              std::memcmp(memory,configured.data(),pageSize)==0,"guard refusal preserved all bytes");
        Check(VirtualFree(memory,0,MEM_RELEASE)!=FALSE,"release isolated fake-manager page");
        Check(!active.load() && !preparedSampling.valid && !recordingOwner.mission,
              "fake-page tests never activate the bridge or authorize an owner");
    }
    RecordingSnapshot partial; partial.mission=0x1000; partial.frameCount=42;
    auto text=SnapshotJson(partial);
    Check(text.find(L"\"frame_count\":null")!=std::wstring::npos,"unread frame value is null, never a guessed zero/value");
    Check(text.find(L"\"offset_count\":null")!=std::wstring::npos,"unknown vector range stays unknown");
    partial.readMask=ReadFrameCount|ReadInterval|ReadAliveBegin|ReadAliveEnd;
    partial.frameCount=0; partial.intervalBits=0x7FC00000; partial.aliveBegin=0x2000; partial.aliveEnd=0x2008;
    text=SnapshotJson(partial);
    Check(text.find(L"\"frame_count\":0")!=std::wstring::npos,"measured zero stays distinguishable from unread count");
    Check(text.find(L"\"interval_bits\":2143289344")!=std::wstring::npos,"nonfinite interval uses valid JSON integer raw bits");
    Check(text.find(L"\"alive_count\":2")!=std::wstring::npos,"audited four-byte alive IDs count");
    partial.aliveEnd=0x1FFC;
    Check(SnapshotJson(partial).find(L"\"alive_count\":null")!=std::wstring::npos,"inverted range never underflows into fabricated count");
    Check(FailedChecksJson(TooFewFrames|MissingOffsets)==L"[\"fewer_than_two_frames\",\"missing_offset_buffer\"]",
          "multi-cause refusal identifiers remain structured");
    recordingFrames=42; recordingFrameSource=L"finalize_after"; recordingHasBoundSnapshot=true;
    recordingHasFinalSnapshots=true; recordingBound=partial; recordingBefore=partial; recordingAfter=partial;
    recordingFailedChecks=TooFewFrames; recordingState=L"failed";
    Check(SamplingJson(recordingSampling)==L"null","sampling evidence is absent until explicit preparation is consumed");
    recordingSampling.valid=true; recordingSampling.fps=60.0f; recordingSampling.thread=42; recordingSampling.manager=0x2000;
    recordingSampling.before={0x7FC00000,0x7F800000};
    Check(MakeSamplingRate(60.0f,recordingSampling.after),"valid configured sampling evidence");
    const auto result=RecordingJsonLocked();
    Check(result.find(L"\"frame_count\":42")!=std::wstring::npos &&
          result.find(L"\"frame_count_source\":\"finalize_after\"")!=std::wstring::npos,
          "failed result can retain observed final count instead of stale bind count");
    Check(result.find(L"\"bind_snapshot\":{")!=std::wstring::npos &&
          result.find(L"\"finalize_before\":{")!=std::wstring::npos && result.find(L"\"finalize_after\":{")!=std::wstring::npos,
          "result preserves all lifecycle snapshots");
    Check(result.find(L"\"sampling_configuration\":{")!=std::wstring::npos &&
          result.find(L"\"source\":\"explicit_native_sampler_configuration\"")!=std::wstring::npos &&
          result.find(L"\"fps_bits\":1114636288")!=std::wstring::npos &&
          result.find(L"\"interval_bits\":1015580809")!=std::wstring::npos &&
          result.find(L"\"fps\":null")!=std::wstring::npos && result.find(L"\"measured_cache_fps\":null")!=std::wstring::npos,
          "configured sampler bits are evidence separate from unknown measured cache FPS");
    wchar_t bounded[4]={L'!',L'!',L'!',L'!'};
    Check(GetRecordingResult(bounded,3)==static_cast<int>(result.size()+1) && bounded[2]==0 && bounded[3]==L'!',
          "expanded JSON keeps the bounded query ABI");
    Check(!active.load(),"format tests never activate native bridge");
    Check(result.find(L"\"deferred_replay_updates\":0")!=std::wstring::npos &&
          result.find(L"\"recording_preview_lease\":false")!=std::wstring::npos,
          "recording JSON exposes explicit idle-lease and deferred-update diagnostics after isolated regression cleanup");
    std::cout<<"PASS: snapshot provenance, measured zero, raw float bits, refusal/lifecycle JSON, isolated fake-page sampler checks, and live/cancel/idle/playback/generation wrapper ownership with exact pointer/float forwarding and exception propagation\n";
}
