// Included inside namespace bar after the bounded reader/logger definitions.
// All engine calls execute synchronously on the natural FinalizeMission thread.
struct RecordingOwner {
    std::uintptr_t mission{},manager{},scene{};
    DWORD thread{};
};
std::mutex recordingMutex;
RecordingOwner recordingOwner;
std::wstring recordingState=L"unbound",recordingError,recordingPath;
std::uint64_t recordingFrames{},recordingHeaderSize{},recordingIpoSize{};
DWORD recordingBindThread{},recordingFinalizeThread{};
RecordingSnapshot recordingBound,recordingBefore,recordingAfter;
bool recordingHasBoundSnapshot{},recordingHasFinalSnapshots{};
std::uint32_t recordingFailedChecks{};
std::wstring recordingFrameSource=L"not_captured";
struct PreparedSampling {
    bool valid{};
    std::uintptr_t engine{},editor{},manager{};
    DWORD thread{};
    std::uint64_t editorGeneration{};
    float fps{};
    SamplingRate before{},after{};
};
PreparedSampling preparedSampling,recordingSampling;
struct RecordingPreviewLease {
    bool valid{};
    RecordingOwner owner;
    std::uintptr_t engine{},editor{};
    std::uint64_t editorGeneration{};
};
RecordingPreviewLease recordingPreviewLease;
std::atomic<std::uint64_t> deferredReplayUpdates{0};

// Callers hold recordingMutex. The Qt constructor-thread gate is additionally
// required for writes; this lock alone does not retain an engine object.
RecordingReadinessSnapshot CaptureRecordingReadinessLocked() noexcept {
    RecordingReadinessSnapshot snapshot;
    snapshot.active=active.load(std::memory_order_acquire);
    if(snapshot.active){
        snapshot.globalsReadable=ReadValue(nativeBase+EngineGlobalRva,snapshot.engine) &&
            ReadValue(nativeBase+EditorApplicationGlobalRva,snapshot.application);
        if(snapshot.globalsReadable && snapshot.engine && snapshot.application &&
           snapshot.engine<=UINTPTR_MAX-0x458 && snapshot.application<=UINTPTR_MAX-0x80){
            snapshot.globalsReadable=ReadValue(snapshot.engine+0x450,snapshot.manager) &&
                ReadValue(snapshot.application+0x78,snapshot.editor);
            if(snapshot.globalsReadable && snapshot.editor){
                snapshot.editorReadable=ReadValue(snapshot.editor,snapshot.editorVtable);
                if(snapshot.manager && snapshot.manager<=UINTPTR_MAX-0x114)
                    snapshot.managerReadable=ReadValue(snapshot.manager+0x110,snapshot.state);
            }
        } else snapshot.globalsReadable=false;
        snapshot.ownerPending=recordingOwner.mission!=0 || recordingState==L"saving";
    }
    return snapshot;
}
const wchar_t* RecordingReadinessReason(RecordingReadiness readiness) noexcept {
    const wchar_t* text=L"回放录制尚未就绪。";
    switch(readiness){
    case RecordingReadiness::Ready: text=L"录制前置检查通过；录制期间请保持 Replay Editor 打开。"; break;
    case RecordingReadiness::Inactive: text=L"原生录制桥未启用，或当前游戏版本不受支持。"; break;
    case RecordingReadiness::HostUnavailable: text=L"编辑器原生服务尚未初始化，暂不能录制。"; break;
    case RecordingReadiness::MissingManager:
    case RecordingReadiness::MissingEditor: text=L"回放管理器未初始化。请先打开 Show Replay Editor（显示回放编辑器），并保持窗口打开。"; break;
    case RecordingReadiness::Unreadable: text=L"无法安全读取回放管理器状态，暂不能录制。"; break;
    case RecordingReadiness::WrongEditor: text=L"Replay Editor 对象未通过当前版本校验，暂不能录制。"; break;
    case RecordingReadiness::WrongOwner: text=L"当前回放管理器不属于已验证的 Replay Editor，暂不能录制。"; break;
    case RecordingReadiness::Busy: text=L"回放管理器正在录制、播放或渲染。请先结束当前操作。"; break;
    case RecordingReadiness::OwnerPending: text=L"已有待保存的录制任务，请先结束或取消它。"; break;
    }
    return text;
}
void CopyRecordingReason(const wchar_t* text,wchar_t* reason,int capacity) noexcept {
    if(reason && capacity>0){const auto count=(std::min)(wcslen(text),static_cast<std::size_t>(capacity-1));
        std::memcpy(reason,text,count*sizeof(wchar_t)); reason[count]=0;}
}
int CheckRecordingReady(wchar_t* reason,int capacity) {
    std::lock_guard<std::mutex> lock(recordingMutex);
    const auto readiness=EvaluateRecordingReady(CaptureRecordingReadinessLocked(),nativeBase);
    CopyRecordingReason(RecordingReadinessReason(readiness),reason,capacity);
    // A preflight snapshot, not a lifetime lease: this function does not create,
    // retain, reset, show or mutate any engine/Qt object.
    return readiness==RecordingReadiness::Ready?1:0;
}

bool WriteSamplingRate(std::uintptr_t manager,const SamplingRate& requested,
                       SamplingRate& previous,SamplingRate& observed) noexcept {
    if(!manager || manager>UINTPTR_MAX-0x140) return false;
    const auto address=manager+0x138;
    if(address%8) return false;
    MEMORY_BASIC_INFORMATION info{};
    if(VirtualQuery(reinterpret_cast<const void*>(address),&info,sizeof(info))!=sizeof(info) ||
       info.State!=MEM_COMMIT || (info.Protect&(PAGE_GUARD|PAGE_NOACCESS)) ||
       ((info.Protect&0xFF)!=PAGE_READWRITE && (info.Protect&0xFF)!=PAGE_WRITECOPY)) return false;
    const auto region=reinterpret_cast<std::uintptr_t>(info.BaseAddress);
    if(address<region || address-region>info.RegionSize || info.RegionSize-(address-region)<sizeof(SamplingRate) ||
       !ReadValue(address,previous)) return false;
    LONG64 oldBits{},newBits{};
    std::memcpy(&oldBits,&previous,sizeof(oldBits));
    std::memcpy(&newBits,&requested,sizeof(newBits));
    // Publish the audited adjacent pair together; never expose a half-written
    // FPS/interval. Do not change protection or overwrite a concurrent update.
    if(InterlockedCompareExchange64(reinterpret_cast<volatile LONG64*>(address),newBits,oldBits)!=oldBits) return false;
    return ReadValue(address,observed) && observed.fpsBits==requested.fpsBits && observed.intervalBits==requested.intervalBits;
}

RecordingSnapshot CaptureRecording(std::uintptr_t mission) noexcept {
    RecordingSnapshot s; s.mission=mission;
    const auto read=[&s](std::uintptr_t object,std::uintptr_t offset,auto& value,std::uint64_t bit) noexcept {
        if(object && object<=UINTPTR_MAX-offset && ReadValue(object+offset,value)) s.readMask|=bit;
    };
    read(nativeBase,EngineGlobalRva,s.engine,ReadEngine);
    read(s.engine,0x450,s.manager,ReadManager);
    // Independent bounded reads preserve partial evidence instead of hiding
    // every later field behind the first failed pointer/FILE check.
    read(mission,0x18,s.missionScene,ReadMissionScene);
    read(mission,0x106C618,s.recordingFlag,ReadRecordingFlag);
    read(s.manager,0x110,s.state,ReadManagerState);
    read(s.manager,0x2D8,s.managerScene,ReadManagerScene);
    read(s.manager,0x160,s.frameCount,ReadFrameCount);
    read(s.manager,0x228,s.lastWritten,ReadLastWritten);
    read(s.manager,0x230,s.aliveBegin,ReadAliveBegin);
    read(s.manager,0x238,s.aliveEnd,ReadAliveEnd);
    read(s.manager,0x260,s.offsetBegin,ReadOffsetBegin);
    read(s.manager,0x268,s.offsetEnd,ReadOffsetEnd);
    read(s.manager,0x200,s.fileObject,ReadFileObject);
    read(s.fileObject,8,s.file,ReadFileHandle);
    read(nativeBase,0x1821D88,s.currentMission,ReadCurrentMission);
    read(nativeBase,0x1821DB0,s.missionSingletonInitialized,ReadSingletonInitialized);
    read(mission,0x106C674,s.missionNativeState,ReadMissionNativeState);
    read(s.engine,0x290,s.engineDtBits,ReadEngineDt);
    read(s.manager,0x138,s.rateBits,ReadRate);
    read(s.manager,0x13C,s.intervalBits,ReadInterval);
    read(s.manager,0x144,s.accumulatorBits,ReadAccumulator);
    s.readable=(s.readMask&RequiredRecordingReads)==RequiredRecordingReads && s.engine && s.manager && s.fileObject &&
        mission<=UINTPTR_MAX-0x106C619 && s.manager<=UINTPTR_MAX-0x9C0;
    s.recordingEnabled=s.recordingFlag==1;
    return s;
}
bool ShouldSuspendOwnedReplayUpdate(void* editorPointer) {
    std::lock_guard<std::mutex> lock(recordingMutex);
    if(!recordingPreviewLease.valid) return false;
    ReplayUpdateSnapshot snapshot;
    snapshot.editor=reinterpret_cast<std::uintptr_t>(editorPointer);
    snapshot.ownerMission=recordingPreviewLease.owner.mission;
    snapshot.ownerManager=recordingPreviewLease.owner.manager;
    snapshot.ownerScene=recordingPreviewLease.owner.scene;
    snapshot.ownerThread=recordingPreviewLease.owner.thread;
    snapshot.constructorThread=replayEditorConstructorThread.load(std::memory_order_acquire);
    snapshot.callerThread=GetCurrentThreadId();
    snapshot.threadConflict=replayEditorThreadConflict.load(std::memory_order_acquire);
    snapshot.editorState=CaptureRecordingReadinessLocked();
    snapshot.leaseMatchesGeneration=recordingPreviewLease.editorGeneration!=0 &&
        recordingPreviewLease.editorGeneration==replayEditorGeneration.load(std::memory_order_acquire);
    snapshot.samplingMatchesOwner=recordingSampling.valid && recordingSampling.editor==snapshot.editor &&
        recordingPreviewLease.editor==snapshot.editor && recordingPreviewLease.engine==snapshot.editorState.engine &&
        recordingSampling.engine==snapshot.editorState.engine && recordingSampling.manager==snapshot.ownerManager &&
        recordingSampling.thread==snapshot.ownerThread;
    snapshot.retainedIdleLease=true; // Published only after successful owner binding.
    // Release only a verified lease. A wrong pointer/thread does not mutate it.
    if(HasOwnedReplayUpdateIdentity(snapshot,nativeBase) &&
       (snapshot.editorState.state==2 || snapshot.editorState.state==3)){
        recordingPreviewLease={};
        Log(L"Loaded native playback/render state; released owned recording preview lease");
        return false;
    }
    if(snapshot.editorState.state==0) return CanSuspendOwnedReplayUpdate(snapshot,nativeBase);
    // Read through the bounded reader, never dereference an untrusted/stale
    // owner. All identities are rechecked on the actual periodic-update thread.
    snapshot.missionState=CaptureRecording(snapshot.ownerMission);
    return CanSuspendOwnedReplayUpdate(snapshot,nativeBase);
}
std::wstring DecodeEnginePath(const EngineStringResult& value) {
    Require(IsEngineStringLayout(value,nativeBase),
        "Invalid engine cache path string");
    std::vector<char> bytes(static_cast<std::size_t>(value.length)+1);
    Require(ReadAt(reinterpret_cast<std::uintptr_t>(value.data),bytes.data(),bytes.size()) && bytes.back()==0 &&
        std::find(bytes.begin(),bytes.end()-1,'\0')==bytes.end()-1,"Unreadable/embedded-NUL cache path");
    const int required=MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,bytes.data(),static_cast<int>(value.length),nullptr,0);
    Require(required>0,"Cache path is not valid UTF-8; no guessed code-page conversion performed");
    std::wstring text(static_cast<std::size_t>(required),L'\0');
    Require(MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,bytes.data(),static_cast<int>(value.length),text.data(),required)==required,
        "Cannot decode engine cache path");
    return text;
}
std::wstring ManagerCachePath(std::uintptr_t manager) {
    EngineStringResult path;
    Require(ReadAt(manager+0x208,&path,sizeof(path)),"Cannot read manager cache path");
    return DecodeEnginePath(path);
}
std::wstring JsonString(const std::wstring& value) {
    std::wstring text=L"\"";
    constexpr wchar_t hex[]=L"0123456789abcdef";
    for(const auto c:value){
        if(c==L'"' || c==L'\\'){text+=L'\\'; text+=c;}
        else if(c<32){text+=L"\\u00"; text+=hex[(c>>4)&15]; text+=hex[c&15];}
        else text+=c;
    }
    return text+L"\"";
}
std::wstring HexValue(std::uint64_t value) {
    wchar_t text[24]{}; swprintf_s(text,L"0x%llX",static_cast<unsigned long long>(value)); return JsonString(text);
}
std::wstring SamplingJson(const PreparedSampling& s) {
    if(!s.valid) return L"null";
    char fpsText[32]{};
    const auto formatted=std::to_chars(fpsText,fpsText+sizeof(fpsText),s.fps);
    const std::wstring fps=formatted.ec==std::errc{}?std::wstring(fpsText,formatted.ptr):L"null";
    return L"{\"configured_fps\":"+fps+L",\"source\":\"explicit_native_sampler_configuration\""
        L",\"measured_cache_fps\":null,\"manager\":"+HexValue(s.manager)+L",\"thread\":"+std::to_wstring(s.thread)+
        L",\"previous_fps_bits\":"+std::to_wstring(s.before.fpsBits)+L",\"previous_interval_bits\":"+
        std::to_wstring(s.before.intervalBits)+L",\"fps_bits\":"+std::to_wstring(s.after.fpsBits)+
        L",\"interval_bits\":"+std::to_wstring(s.after.intervalBits)+L"}";
}
std::wstring SnapshotJson(const RecordingSnapshot& s) {
    const auto number=[&s](std::uint64_t bit,std::uint64_t value){return (s.readMask&bit)?std::to_wstring(value):L"null";};
    const auto address=[&s](std::uint64_t bit,std::uintptr_t value){return (s.readMask&bit)?HexValue(value):L"null";};
    const auto aliveValid=(s.readMask&(ReadAliveBegin|ReadAliveEnd))==(ReadAliveBegin|ReadAliveEnd) &&
        s.aliveEnd>=s.aliveBegin && (s.aliveEnd-s.aliveBegin)%4==0;
    const auto offsetsValid=(s.readMask&(ReadOffsetBegin|ReadOffsetEnd))==(ReadOffsetBegin|ReadOffsetEnd) &&
        s.offsetEnd>=s.offsetBegin && (s.offsetEnd-s.offsetBegin)%8==0;
    return L"{\"read_mask\":"+HexValue(s.readMask)+L",\"readable\":"+(s.readable?L"true":L"false")+
        L",\"mission\":"+HexValue(s.mission)+L",\"engine\":"+address(ReadEngine,s.engine)+
        L",\"manager\":"+address(ReadManager,s.manager)+L",\"mission_scene\":"+address(ReadMissionScene,s.missionScene)+
        L",\"manager_scene\":"+address(ReadManagerScene,s.managerScene)+L",\"recording_flag\":"+number(ReadRecordingFlag,s.recordingFlag)+
        L",\"state\":"+number(ReadManagerState,s.state)+L",\"frame_count\":"+number(ReadFrameCount,s.frameCount)+
        L",\"last_written\":"+((s.readMask&ReadLastWritten)?std::to_wstring(s.lastWritten):L"null")+
        L",\"alive_begin\":"+address(ReadAliveBegin,s.aliveBegin)+L",\"alive_end\":"+address(ReadAliveEnd,s.aliveEnd)+
        L",\"alive_count\":"+(aliveValid?std::to_wstring((s.aliveEnd-s.aliveBegin)/4):L"null")+
        L",\"offset_begin\":"+address(ReadOffsetBegin,s.offsetBegin)+L",\"offset_end\":"+address(ReadOffsetEnd,s.offsetEnd)+
        L",\"offset_count\":"+(offsetsValid?std::to_wstring((s.offsetEnd-s.offsetBegin)/8):L"null")+
        L",\"file_object\":"+address(ReadFileObject,s.fileObject)+L",\"file\":"+address(ReadFileHandle,s.file)+
        L",\"current_mission\":"+address(ReadCurrentMission,s.currentMission)+
        L",\"mission_singleton_initialized\":"+number(ReadSingletonInitialized,s.missionSingletonInitialized)+
        L",\"mission_native_state\":"+number(ReadMissionNativeState,s.missionNativeState)+
        L",\"engine_dt_bits\":"+number(ReadEngineDt,s.engineDtBits)+L",\"rate_bits\":"+number(ReadRate,s.rateBits)+
        L",\"interval_bits\":"+number(ReadInterval,s.intervalBits)+L",\"accumulator_bits\":"+number(ReadAccumulator,s.accumulatorBits)+L"}";
}
std::wstring FailedChecksJson(std::uint32_t failures) {
    std::wstring text=L"[";
    for(std::size_t i=0;i<RecordingSaveFailureNames.size();++i) if(failures&(1U<<i)){
        if(text.size()>1) text+=L","; text+=JsonString(RecordingSaveFailureNames[i]);
    }
    return text+L"]";
}
std::wstring RecordingJsonLocked() {
    return L"{\"schema_version\":1,\"state\":"+JsonString(recordingState)+L",\"cache_path\":"+JsonString(recordingPath)+
        L",\"frame_count\":"+std::to_wstring(recordingFrames)+L",\"fps\":null,\"header_size\":"+
        std::to_wstring(recordingHeaderSize)+L",\"ipo_size\":"+std::to_wstring(recordingIpoSize)+
        L",\"bind_thread\":"+std::to_wstring(recordingBindThread)+L",\"finalize_thread\":"+
        std::to_wstring(recordingFinalizeThread)+L",\"error\":"+JsonString(recordingError)+
        L",\"frame_count_source\":"+JsonString(recordingFrameSource)+L",\"failed_checks\":"+FailedChecksJson(recordingFailedChecks)+
        L",\"sampling_configuration\":"+SamplingJson(recordingSampling)+
        L",\"deferred_replay_updates\":"+std::to_wstring(deferredReplayUpdates.load(std::memory_order_relaxed))+
        L",\"recording_preview_lease\":"+(recordingPreviewLease.valid?L"true":L"false")+
        L",\"bind_snapshot\":"+(recordingHasBoundSnapshot?SnapshotJson(recordingBound):L"null")+
        L",\"finalize_before\":"+(recordingHasFinalSnapshots?SnapshotJson(recordingBefore):L"null")+
        L",\"finalize_after\":"+(recordingHasFinalSnapshots?SnapshotJson(recordingAfter):L"null")+L"}";
}
void WriteRecordingReport(const std::wstring& text) noexcept {
    try {
        const auto finalPath=logPath+L".recording.json",temporary=finalPath+L".tmp";
        const int required=WideCharToMultiByte(CP_UTF8,WC_ERR_INVALID_CHARS,text.data(),static_cast<int>(text.size()),nullptr,0,nullptr,nullptr);
        if(required<=0) return;
        std::vector<char> bytes(static_cast<std::size_t>(required));
        if(WideCharToMultiByte(CP_UTF8,WC_ERR_INVALID_CHARS,text.data(),static_cast<int>(text.size()),bytes.data(),required,nullptr,nullptr)!=required) return;
        Handle file; file.value=CreateFileW(temporary.c_str(),GENERIC_WRITE,FILE_SHARE_READ,nullptr,CREATE_ALWAYS,FILE_ATTRIBUTE_NORMAL,nullptr);
        if(file.value==INVALID_HANDLE_VALUE) return;
        DWORD written{};
        const bool ok=WriteFile(file.value,bytes.data(),static_cast<DWORD>(bytes.size()),&written,nullptr)!=FALSE && written==bytes.size() && FlushFileBuffers(file.value);
        CloseHandle(file.value); file.value=INVALID_HANDLE_VALUE;
        if(ok) MoveFileExW(temporary.c_str(),finalPath.c_str(),MOVEFILE_REPLACE_EXISTING|MOVEFILE_WRITE_THROUGH);
    } catch(...) { Log(L"Recording result report could not be written; query BAR_GetRecordingResult for the in-memory result"); }
}
int PrepareRecording(float fps,wchar_t* reason,int capacity) {
    std::wstring evidence;
    {
        std::lock_guard<std::mutex> lock(recordingMutex);
        preparedSampling={};
        SamplingRate requested;
        if(!MakeSamplingRate(fps,requested)){
            CopyRecordingReason(L"录制 FPS 必须是 1 到 240 之间的有限数值。",reason,capacity); return 0;
        }
        const auto snapshot=CaptureRecordingReadinessLocked();
        const auto readiness=EvaluateRecordingReady(snapshot,nativeBase);
        if(readiness!=RecordingReadiness::Ready){
            CopyRecordingReason(RecordingReadinessReason(readiness),reason,capacity); return 0;
        }
        const auto thread=GetCurrentThreadId();
        if(!CanPrepareRecording(snapshot,nativeBase,replayEditorConstructorThread.load(std::memory_order_acquire),thread,
                                replayEditorThreadConflict.load(std::memory_order_acquire))){
            Log(L"Recording sampling refused: caller_thread="+std::to_wstring(thread)+L"; constructor_thread="+
                std::to_wstring(replayEditorConstructorThread.load())+L"; thread_conflict="+
                std::to_wstring(replayEditorThreadConflict.load()?1:0));
            CopyRecordingReason(L"未确认当前回放编辑器的构造线程，或调用线程不匹配。请关闭并重新打开 Show Replay Editor 后再试。",reason,capacity);
            return 0;
        }
        // Re-read ownership/state immediately before the data write. No Qt,
        // engine calls, event pumping or asynchronous work occurs in between.
        const auto current=CaptureRecordingReadinessLocked();
        if(EvaluateRecordingReady(current,nativeBase)!=RecordingReadiness::Ready || current.engine!=snapshot.engine ||
           current.application!=snapshot.application || current.editor!=snapshot.editor || current.manager!=snapshot.manager){
            CopyRecordingReason(L"回放管理器在配置前发生变化，已拒绝启动录制。",reason,capacity); return 0;
        }
        PreparedSampling value; value.engine=current.engine; value.editor=current.editor; value.manager=current.manager;
        value.editorGeneration=replayEditorGeneration.load(std::memory_order_acquire);
        if(!value.editorGeneration){CopyRecordingReason(L"回放编辑器缺少有效构造记录，已拒绝启动录制。",reason,capacity); return 0;}
        value.thread=thread; value.fps=fps;
        if(!WriteSamplingRate(current.manager,requested,value.before,value.after)){
            CopyRecordingReason(L"原生采样字段不可写、被并发修改或读回不一致，已拒绝启动录制。",reason,capacity); return 0;
        }
        value.valid=true;
        evidence=SamplingJson(value);
        preparedSampling=value;
        CopyRecordingReason(L"原生录制采样器已配置并读回确认；请保持 Replay Editor 打开。",reason,capacity);
    }
    Log(L"Native sampling configured before mission start: "+evidence);
    return 1;
}
int BindRecordingOwner(void* missionPointer) {
    if(!active.load(std::memory_order_acquire)) return 0;
    const auto snapshot=CaptureRecording(reinterpret_cast<std::uintptr_t>(missionPointer));
    if(!CanBindRecording(snapshot)){Log(L"Recording owner binding rejected: mission is not an initialized scene-recording mission"); return 0;}
    const auto path=ManagerCachePath(snapshot.manager);
    Require(IsAbsoluteCachePath(path.data(),path.size()) && path.find(L"$BASE/")==std::wstring::npos,
        "Relative or virtual cache paths are unsupported; no CWD-based cache location guessed");
    // E12750 first copies its UTF-8 filename into a 256-byte const string.
    EngineStringResult enginePath;
    Require(ReadAt(snapshot.manager+0x208,&enginePath,sizeof(enginePath)) && enginePath.length<240,
        "Cache path exceeds the verified native file opener's fixed filename buffer");
    // Prepare every allocating state value before consuming the preparation or
    // publishing an owner. Diagnostics after the commit cannot undo a real bind.
    std::wstring nextPath=path,nextState=L"bound",json;
    {
        std::lock_guard<std::mutex> lock(recordingMutex);
        if(recordingOwner.mission || recordingState==L"saving") return 0;
        if(!preparedSampling.valid || preparedSampling.engine!=snapshot.engine || preparedSampling.manager!=snapshot.manager ||
           preparedSampling.thread!=GetCurrentThreadId() ||
           preparedSampling.editorGeneration!=replayEditorGeneration.load(std::memory_order_acquire) ||
           (snapshot.readMask&(ReadRate|ReadInterval))!=(ReadRate|ReadInterval) ||
           snapshot.rateBits!=preparedSampling.after.fpsBits || snapshot.intervalBits!=preparedSampling.after.intervalBits){
            Log(L"Recording owner binding rejected: native sampling configuration/manager/thread did not survive mission initialization"); return 0;
        }
        recordingSampling=preparedSampling; preparedSampling={};
        recordingOwner={snapshot.mission,snapshot.manager,snapshot.managerScene,GetCurrentThreadId()};
        recordingPreviewLease={true,recordingOwner,recordingSampling.engine,recordingSampling.editor,recordingSampling.editorGeneration};
        deferredReplayUpdates.store(0,std::memory_order_relaxed);
        recordingState.swap(nextState); recordingError.clear(); recordingPath.swap(nextPath); recordingFrames=snapshot.frameCount;
        recordingFrameSource=L"bind_snapshot"; recordingBound=snapshot; recordingHasBoundSnapshot=true;
        recordingBefore={}; recordingAfter={}; recordingHasFinalSnapshots=false; recordingFailedChecks=0;
        recordingHeaderSize=recordingIpoSize=0; recordingBindThread=recordingOwner.thread; recordingFinalizeThread=0;
        try { json=RecordingJsonLocked(); }
        catch(...) { Log(L"Recording owner bound; initial diagnostic JSON allocation unavailable"); }
    }
    try {
        Log(L"Explicit recording owner bound; natural FinalizeMission will flush before cache serialization; cache="+path);
        Log(L"Recording bind snapshot="+SnapshotJson(snapshot));
        if(!json.empty()) WriteRecordingReport(json);
    } catch(...) { Log(L"Recording owner bound; initial diagnostics unavailable"); }
    return 1;
}
int CancelRecordingOwner(void* missionPointer) {
    std::wstring json;
    {
        std::lock_guard<std::mutex> lock(recordingMutex);
        if(!recordingOwner.mission || recordingOwner.mission!=reinterpret_cast<std::uintptr_t>(missionPointer)) return 0;
        recordingOwner={}; recordingState=L"cancelled"; recordingError=L"Owner binding explicitly cancelled; no cache serializer called";
        json=RecordingJsonLocked();
    }
    WriteRecordingReport(json); Log(L"Recording owner binding cancelled"); return 1;
}
int GetRecordingResult(wchar_t* output,int capacity) {
    std::lock_guard<std::mutex> lock(recordingMutex);
    const auto text=RecordingJsonLocked(); const int required=static_cast<int>(text.size()+1);
    if(output && capacity>0){const auto count=(std::min)(text.size(),static_cast<std::size_t>(capacity-1));
        std::memcpy(output,text.data(),count*sizeof(wchar_t)); output[count]=0;}
    return required;
}
// Corresponds to the exact cleanup at Native+37185F..371873. The engine copy
// constructor at the end of 619C50 initializes the caller's 32-byte storage.
struct EngineResultLifetime {
    EngineStringResult value{};
    bool constructed{};
    ~EngineResultLifetime() noexcept {
        if(!constructed) return;
        char terminator{};
        const auto dataAddress=reinterpret_cast<std::uintptr_t>(value.data);
        if(!IsEngineStringLayout(value,nativeBase) || dataAddress>UINTPTR_MAX-value.length ||
           !ReadValue(dataAddress+value.length,terminator) || terminator!=0){
            Log(L"Replay result failed original-vtable/length/capacity/NUL validation; suspicious buffer retained instead of freed"); return;
        }
        // The verified original vtable already matches; do not forge it on an invalid result.
        std::uintptr_t allocator{};
        if(!ReadValue(nativeBase+EngineAllocatorRva,allocator) || !allocator){
            Log(L"Engine allocator unavailable while releasing replay path; buffer retained"); return;
        }
        using Free=bool (__fastcall*)(void*,void*,unsigned);
        reinterpret_cast<Free>(nativeBase+EngineFreeRva)(reinterpret_cast<void*>(allocator),value.data,0);
        value.data=nullptr; value.length=0;
    }
};
std::uint64_t FileSizeAndPrefix(const std::wstring& path,std::array<std::uint8_t,22>* prefix) {
    Handle file; file.value=CreateFileW(path.c_str(),GENERIC_READ,FILE_SHARE_READ|FILE_SHARE_WRITE|FILE_SHARE_DELETE,nullptr,OPEN_EXISTING,FILE_ATTRIBUTE_NORMAL,nullptr);
    Require(file.value!=INVALID_HANDLE_VALUE,"Serialized cache file cannot be opened");
    LARGE_INTEGER size{}; Require(GetFileSizeEx(file.value,&size) && size.QuadPart>=0,"Cannot read cache file size");
    if(prefix){DWORD count{}; Require(ReadFile(file.value,prefix->data(),static_cast<DWORD>(prefix->size()),&count,nullptr) && count==prefix->size(),"Cache header is truncated");}
    return static_cast<std::uint64_t>(size.QuadPart);
}
void SaveOwnedRecording(const RecordingOwner& owner,const RecordingSnapshot& before) {
    const auto after=CaptureRecording(owner.mission);
    const auto failures=RecordingSaveFailures(before,after,owner.mission,owner.manager,owner.scene);
    {
        std::lock_guard<std::mutex> lock(recordingMutex);
        recordingBefore=before; recordingAfter=after; recordingHasFinalSnapshots=true; recordingFailedChecks=failures;
        if(after.readMask&ReadFrameCount){recordingFrames=after.frameCount; recordingFrameSource=L"finalize_after";}
        else if(before.readMask&ReadFrameCount){recordingFrames=before.frameCount; recordingFrameSource=L"finalize_before";}
    }
    Log(L"Recording finalize before="+SnapshotJson(before)+L" after="+SnapshotJson(after)+L" failed_checks="+FailedChecksJson(failures));
    Require(GetCurrentThreadId()==owner.thread,"FinalizeMission changed thread; cache save refused");
    if(failures){
        const auto names=FailedChecksJson(failures);
        std::string namesAscii; namesAscii.reserve(names.size());
        for(const auto c:names) namesAscii+=static_cast<char>(c); // Policy identifiers are fixed ASCII.
        throw std::runtime_error("Natural recording flush failed checks; see structured failed_checks and finalize snapshots: "+
            namesAscii);
    }
    const auto path=ManagerCachePath(owner.manager);
    {std::lock_guard<std::mutex> lock(recordingMutex); Require(path==recordingPath,"Recording cache path changed after owner binding"); recordingFrames=after.frameCount;}
    EngineResultLifetime result;
    using Writer=EngineStringResult* (__fastcall*)(void*,EngineStringResult*);
    auto* returned=reinterpret_cast<Writer>(nativeBase+WriteReplayRva)(reinterpret_cast<void*>(owner.manager),&result.value);
    result.constructed=returned==&result.value;
    Require(returned==&result.value,"Replay writer returned an unexpected result buffer");
    Require(DecodeEnginePath(result.value)==path,"Replay writer returned a different cache directory");
    Require(IsAbsoluteCachePath(path.data(),path.size()),"Written cache path is unexpectedly relative");
    const auto& resolved=path; // Exact engine pathname; never resolve a guessed CWD-relative location.
    std::array<std::uint8_t,22> header{};
    const auto headerSize=FileSizeAndPrefix(resolved+L"\\header_data.bin",&header);
    const auto ipoSize=FileSizeAndPrefix(resolved+L"\\ipo_data.bin",nullptr);
    Require(ValidateCacheHeader(header,after.frameCount,headerSize,ipoSize),"Written cache failed ReplayVersion/frame-count/minimum-size verification");
    std::wstring json;
    {std::lock_guard<std::mutex> lock(recordingMutex); recordingPath=resolved; recordingFrames=after.frameCount;
        recordingHeaderSize=headerSize; recordingIpoSize=ipoSize; recordingState=L"saved"; recordingError.clear(); json=RecordingJsonLocked();}
    WriteRecordingReport(json);
    Log(L"Owned recording cache saved and basic header/IPO verified: frames="+std::to_wstring(after.frameCount)+L" cache="+resolved+
        L"; ReplayEditor load/render not yet verified; fps unknown");
}
__declspec(noinline) void __fastcall GuardFinalizeRecording(void* missionPointer) {
    RecordingOwner owner; RecordingSnapshot before; bool owned=false;
    try {
        std::lock_guard<std::mutex> lock(recordingMutex);
        if(recordingOwner.mission==reinterpret_cast<std::uintptr_t>(missionPointer) && recordingOwner.mission){
            owner=recordingOwner; recordingOwner={}; owned=true;
            before=CaptureRecording(owner.mission); recordingState=L"saving"; recordingFinalizeThread=GetCurrentThreadId();
        }
    } catch(...) {Log(L"Recording-owner lookup failed; original FinalizeMission stop still executes");}
    // Always call the unchanged stop exactly once, including unowned missions.
    // Its exceptions/assertions retain their original behavior.
    originalStop(missionPointer);
    if(!owned) return;
    try {SaveOwnedRecording(owner,before);}
    catch(const std::exception& e){
        std::wstring json;
        {std::lock_guard<std::mutex> lock(recordingMutex); recordingState=L"failed"; recordingError=ErrorText(e); json=RecordingJsonLocked();}
        WriteRecordingReport(json); Log(L"Owned recording cache save refused/failed: "+ErrorText(e));
    } catch(...) {
        {std::lock_guard<std::mutex> lock(recordingMutex); recordingState=L"failed"; recordingError=L"Unexpected cache serialization failure";}
        Log(L"Owned recording cache save failed; original mission cleanup continues");
    }
    // Caller DE78E9 reloads its preserved RSI mission into RCX, then calls
    // BC78E0 cleanup. No original instruction or mission pointer is displaced.
}
