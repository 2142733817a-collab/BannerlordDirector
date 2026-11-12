#pragma once
#include <array>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <cmath>
#include <limits>

// Pure policy/encoding helpers: tests never load the game or install a hook.
namespace bar {
inline constexpr std::uint32_t NativeTimestamp = 0x6A73251D;
inline constexpr std::uint32_t NativeImageSize = 0x01A57000;
inline constexpr std::uint64_t NativeFileSize = 26269144;
inline constexpr char NativeSha256[] = "b87f2439e0869945e6aa4a0ada3d8ee735d6e12276aecfea84dce44379243413";
inline constexpr std::uintptr_t AddClipRva = 0xEA5380;
inline constexpr std::uintptr_t EditorVtableRva = 0x147B1A8;
inline constexpr std::uintptr_t QFlagIatRva = 0x1290DD8;
inline constexpr std::uintptr_t SlotLiteralRva = 0x14796E0;
inline constexpr std::uintptr_t SlotCallerReturnRva = 0xEA0BBE;
inline constexpr char BadSlot[] = "1on_keyframe_added(float, float, float, float, bool)";
// qFlagLocation expects a second NUL-separated source location after the name.
inline constexpr char FixedSlot[] = "1on_keyframe_added(float, float, float, float)\0BannerlordAnimationRender:verified-ReplayEditor-slot";
inline constexpr char OriginalSignal[] = "2keyframe_added_internal(float, float, float, float, bool)";

struct CallSite {
    std::uintptr_t callRva;
    std::uintptr_t blockRva;
    std::array<std::uint8_t, 16> expected;
};
// All verified direct CALL/JMP references to AddClip in this exact image.
// The address is absent from absolute 64-bit pointers in this image. This does
// not promise coverage of a new external plugin calling the function directly.
inline constexpr std::array<CallSite, 2> AddClipSites{{
    {0xE84B1A, 0xE84B10, {0x02,0x00,0xE9,0x80,0x07,0x00,0x00,0x49,0x8B,0xCE,0xE8,0x61,0x08,0x02,0x00,0xE9}},
    {0xEA39C7, 0xEA39C0, {0x24,0xFB,0x3E,0x00,0x48,0x8B,0xCF,0xE8,0xB4,0x19,0x00,0x00,0x48,0x8D,0x8F,0xB8}}
}};
inline constexpr std::uintptr_t StopRecordingRva = 0xBC83D0;
inline constexpr std::uintptr_t WriteReplayRva = 0x619C50;
inline constexpr std::uintptr_t EngineGlobalRva = 0x18DEEF0;
inline constexpr std::uintptr_t EditorApplicationGlobalRva = 0x18DEFD8;
inline constexpr std::uintptr_t EngineAllocatorRva = 0x18EAE00;
inline constexpr std::uintptr_t EngineFreeRva = 0xE098C0;
inline constexpr std::uintptr_t StringVtableRva = 0x1469818;
inline constexpr CallSite FinalizeSite{0xDE78E4,0xDE78E0,
    {0xFF,0x48,0x8B,0xCE,0xE8,0xE7,0x0A,0xDE,0xFF,0x48,0x8B,0xCE,0xE8,0xEF,0xFF,0xDD}};
inline constexpr std::uintptr_t ReplayUpdateRva = 0xEA3370;
// Qt editor application's periodic update: RCX=ReplayEditor, XMM1=float dt.
// This replaces the caller only; no original function/prologue is displaced.
inline constexpr CallSite ReplayUpdateSite{0xB0D07,0xB0D00,
    {0x85,0xC9,0x74,0x08,0x0F,0x28,0xCE,0xE8,0x64,0x26,0xDF,0x00,0x48,0x8B,0x8F,0x80}};
inline constexpr std::array<CallSite,4> CodeSites{{AddClipSites[0],AddClipSites[1],FinalizeSite,ReplayUpdateSite}};
inline constexpr std::array<std::uintptr_t,4> CodeTargets{{AddClipRva,AddClipRva,StopRecordingRva,ReplayUpdateRva}};
inline constexpr std::array<std::uint8_t, 26> AddClipPrologue{{0x48,0x8B,0xC4,0x55,0x41,0x54,0x41,0x55,0x41,0x56,0x41,0x57,0x48,0x8D,0xA8,0x08,0xFE,0xFF,0xFF,0x48,0x81,0xEC,0xD0,0x02,0x00,0x00}};
inline constexpr std::array<std::uint8_t, 22> FrameReads{{0x41,0x8B,0x86,0xA8,0x0D,0x00,0x00,0x89,0x47,0x30,0x41,0x8B,0x86,0xB8,0x0D,0x00,0x00,0xFF,0xC8,0x89,0x47,0x34}};
inline constexpr std::array<std::uint8_t, 24> SceneRead{{0x49,0x8B,0x8E,0x30,0x0F,0x00,0x00,0x48,0x81,0xC1,0xC8,0x2C,0x00,0x00,0x48,0x8D,0x54,0x24,0x38,0xE8,0x36,0x71,0x8D,0xFF}};
inline constexpr std::array<std::uint8_t, 32> SlotCalls{{0x48,0x8D,0x0D,0x28,0x8B,0x5D,0x00,0xFF,0x15,0x1A,0x02,0x3F,0x00,0x48,0x8B,0xD8,0x48,0x8D,0x0D,0x98,0x8A,0x5D,0x00,0xFF,0x15,0x0A,0x02,0x3F,0x00,0x4C,0x8B,0xC0}};
inline constexpr std::array<std::uint32_t, 5> KeyframeMetaRow{{57,4,299,2,10}};
inline constexpr std::array<std::uint32_t, 5> KeyframeMetaTypes{{43,38,38,38,38}};

inline bool FingerprintMetadata(std::uint16_t machine, std::uint16_t magic,
                                std::uint32_t timestamp, std::uint32_t imageSize,
                                std::uint64_t fileSize) noexcept {
    return machine == 0x8664 && magic == 0x20B && timestamp == NativeTimestamp &&
           imageSize == NativeImageSize && fileSize == NativeFileSize;
}
inline bool FingerprintDigest(const char* digest, std::size_t length) noexcept {
    return digest && length == 64 && std::memcmp(digest, NativeSha256, 64) == 0;
}
inline bool IsSlotRewrite(std::uintptr_t base, std::uintptr_t caller,
                          std::uintptr_t literal) noexcept {
    return caller == base + SlotCallerReturnRva && literal == base + SlotLiteralRva;
}
enum class ReplayDecision { Allow, Unreadable, WrongObject, MissingScene, InvalidFrames };
struct ReplaySnapshot {
    bool readable{};
    std::uintptr_t vtable{};
    std::uintptr_t scene{};
    std::int32_t start{};
    std::int32_t endExclusive{};
};
inline ReplayDecision EvaluateReplay(const ReplaySnapshot& value, std::uintptr_t nativeBase) noexcept {
    if (!value.readable) return ReplayDecision::Unreadable;
    if (value.vtable != nativeBase + EditorVtableRva) return ReplayDecision::WrongObject;
    if (!value.scene) return ReplayDecision::MissingScene;
    // AddClip copies start and (endExclusive-1) to signed 32-bit clip frames.
    // Render validates start<end, so at least two frames are required.
    const auto last = static_cast<std::int64_t>(value.endExclusive) - 1;
    if (value.start < 0 || last <= value.start) return ReplayDecision::InvalidFrames;
    return ReplayDecision::Allow;
}
inline bool EncodeAuditedCall(const CallSite& site, std::uintptr_t originalTargetRva, std::uintptr_t nativeBase,
                            std::uintptr_t stub, const std::array<std::uint8_t,16>& current,
                            std::array<std::uint8_t,16>& output) noexcept {
    if (current != site.expected || site.blockRva % 16 || site.callRva < site.blockRva) return false;
    const auto offset = site.callRva - site.blockRva;
    if (offset > 11 || current[offset] != 0xE8) return false;
    std::int32_t original{};
    std::memcpy(&original, current.data() + offset + 1, 4);
    if (static_cast<std::int64_t>(site.callRva + 5) + original != static_cast<std::int64_t>(originalTargetRva)) return false;
    const auto delta = static_cast<std::int64_t>(stub) - static_cast<std::int64_t>(nativeBase + site.callRva + 5);
    if (delta < (std::numeric_limits<std::int32_t>::min)() || delta > (std::numeric_limits<std::int32_t>::max)()) return false;
    output = current;
    const auto rel = static_cast<std::int32_t>(delta);
    std::memcpy(output.data() + offset + 1, &rel, 4);
    return true;
}
inline bool EncodeGuardCall(const CallSite& site, std::uintptr_t nativeBase,
                            std::uintptr_t stub, const std::array<std::uint8_t,16>& current,
                            std::array<std::uint8_t,16>& output) noexcept {
    return EncodeAuditedCall(site,AddClipRva,nativeBase,stub,current,output);
}

// Phase 2: exact in-memory ABI and natural-finalization proof points.
inline constexpr std::array<std::uint8_t,32> WriterPrologue{{0x48,0x89,0x54,0x24,0x10,0x55,0x53,0x56,0x57,0x41,0x54,0x41,0x55,0x41,0x56,0x41,0x57,0x48,0x8D,0x6C,0x24,0xE1,0x48,0x81,0xEC,0x88,0x00,0x00,0x00,0x48,0xC7,0x45}};
inline constexpr std::array<std::uint8_t,18> WriterResultCtor{{0x48,0x8B,0xD7,0x49,0x8B,0xCE,0xE8,0xEC,0xFF,0x7E,0x00,0x83,0x4D,0xC7,0x01,0x49,0x8B,0xC6}};
inline constexpr std::array<std::uint8_t,40> StringCopyInit{{0x48,0x8D,0x05,0xFE,0x15,0x4D,0x00,0x48,0x89,0x01,0x33,0xF6,0x48,0x89,0x71,0x08,0x89,0x71,0x10,0x48,0x8D,0x05,0x0B,0xF8,0x65,0x00,0x48,0x89,0x01,0x48,0x89,0x71,0x18,0x48,0x89,0x71,0x08,0x89,0x71,0x10}};
inline constexpr std::array<std::uint8_t,25> StringRelease{{0x48,0x89,0x7C,0x24,0x30,0x45,0x33,0xC0,0x48,0x8B,0x54,0x24,0x38,0x48,0x8B,0x0D,0x8D,0x95,0x57,0x01,0xE8,0x48,0x80,0xA9,0x00}};
inline constexpr std::array<std::uint8_t,32> AllocatorFreePrologue{{0x48,0x89,0x5C,0x24,0x08,0x57,0x48,0x83,0xEC,0x20,0x48,0x8B,0xFA,0x48,0x8B,0xD9,0x48,0x85,0xD2,0x74,0x51,0x48,0x8B,0xCA,0xE8,0x63,0x0D,0x04,0x00,0x4C,0x8B,0xC0}};
inline constexpr std::array<std::uint8_t,20> StopFlag{{0xC6,0x81,0xD4,0x67,0x1B,0x01,0x01,0x80,0xB9,0x18,0xC6,0x06,0x01,0x00,0x0F,0x84,0x95,0x01,0x00,0x00}};
inline constexpr std::array<std::uint8_t,20> StopFlush{{0xB2,0x01,0x48,0x8B,0xCF,0xE8,0xE3,0xB8,0xA5,0xFF,0xC7,0x87,0xB8,0x09,0x00,0x00,0x01,0x00,0x00,0x00}};
inline constexpr std::array<std::uint8_t,6> StopState{{0x89,0xB7,0x10,0x01,0x00,0x00}};
inline constexpr std::array<std::uint8_t,14> ManagerGetter{{0x48,0x8B,0x1D,0x43,0x11,0x64,0x01,0x48,0x8B,0x83,0x50,0x04,0x00,0x00}};

inline constexpr std::array<std::uint8_t,7> RecordingStartStateRead{{0x83,0xBF,0x10,0x01,0x00,0x00,0x00}};
inline constexpr std::array<std::uint8_t,14> ReplayManagerOwnership{{0x48,0x8B,0x05,0x18,0xBC,0xA3,0x00,0x48,0x89,0x98,0x50,0x04,0x00,0x00}};
// Native .rec conversion establishes two adjacent float32 fields; start/reset
// preserves them. These bytes are checked in the loaded image before activation.
inline constexpr std::array<std::uint8_t,32> RecordingRateWriter{{0xF3,0x0F,0x11,0x8F,0x90,0x0D,0x00,0x00,0xF3,0x0F,0x10,0x05,0xCC,0xED,0x5F,0x00,0xF3,0x0F,0x5E,0xC1,0xF3,0x0F,0x11,0x87,0x94,0x0D,0x00,0x00,0x45,0x85,0xF6,0x74}};
inline constexpr std::array<std::uint8_t,29> RecordingRateSampler{{0xF3,0x0F,0x58,0xB3,0x44,0x01,0x00,0x00,0xF3,0x0F,0x10,0x83,0x3C,0x01,0x00,0x00,0x0F,0x2F,0xF0,0xF3,0x0F,0x11,0xB3,0x44,0x01,0x00,0x00,0x72,0x34}};
inline constexpr std::array<std::uint8_t,8> RecordingStartReset{{0x48,0x8B,0xCF,0xE8,0x55,0xB3,0x00,0x00}};
inline constexpr std::array<std::uint8_t,7> RecordingAccumulatorReset{{0x44,0x89,0xA1,0x44,0x01,0x00,0x00}};
struct SamplingRate {
    std::uint32_t fpsBits{},intervalBits{};
};
static_assert(sizeof(SamplingRate)==8,"Audited two-float sampling-rate pair");
inline bool MakeSamplingRate(float fps,SamplingRate& result) noexcept {
    if(!std::isfinite(fps) || fps<1.0f || fps>240.0f) return false;
    const float interval=1.0f/fps;
    if(!std::isfinite(interval) || interval<=0.0f) return false;
    std::memcpy(&result.fpsBits,&fps,sizeof(fps));
    std::memcpy(&result.intervalBits,&interval,sizeof(interval));
    return true;
}
enum class RecordingReadiness { Ready, Inactive, HostUnavailable, MissingManager, MissingEditor, Unreadable, WrongEditor, WrongOwner, Busy, OwnerPending };
struct RecordingReadinessSnapshot {
    bool active{},globalsReadable{},editorReadable{},managerReadable{},ownerPending{};
    std::uintptr_t engine{},application{},manager{},editor{},editorVtable{};
    std::uint32_t state{};
};
inline RecordingReadiness EvaluateRecordingReady(const RecordingReadinessSnapshot& s,std::uintptr_t base) noexcept {
    if(!s.active) return RecordingReadiness::Inactive;
    if(!s.globalsReadable || !s.engine || !s.application) return RecordingReadiness::HostUnavailable;
    if(!s.manager) return RecordingReadiness::MissingManager;
    if(!s.editor) return RecordingReadiness::MissingEditor;
    if(!s.editorReadable) return RecordingReadiness::Unreadable;
    if(s.editorVtable!=base+EditorVtableRva) return RecordingReadiness::WrongEditor;
    if(s.editor>UINTPTR_MAX-0xC58 || s.manager!=s.editor+0xC58) return RecordingReadiness::WrongOwner;
    if(!s.managerReadable) return RecordingReadiness::Unreadable;
    if(s.state!=0) return RecordingReadiness::Busy;
    if(s.ownerPending) return RecordingReadiness::OwnerPending;
    return RecordingReadiness::Ready;
}
inline bool CanPrepareRecording(const RecordingReadinessSnapshot& s,std::uintptr_t base,
                                std::uint32_t constructorThread,std::uint32_t callerThread,bool threadConflict) noexcept {
    return EvaluateRecordingReady(s,base)==RecordingReadiness::Ready && constructorThread &&
        constructorThread==callerThread && !threadConflict;
}
struct RecordingSnapshot {
    bool readable{};
    bool recordingEnabled{};
    std::uintptr_t mission{}, manager{}, missionScene{}, managerScene{}, file{};
    std::uint32_t state{};
    std::uint64_t frameCount{};
    std::int32_t lastWritten{-1};
    std::uintptr_t aliveBegin{},aliveEnd{},offsetBegin{},offsetEnd{};
    // Read provenance and sampling gates are diagnostic only. They never relax
    // the owner/flush policy below or mutate the engine's recording state.
    std::uint64_t readMask{};
    std::uintptr_t engine{},fileObject{},currentMission{};
    std::uint32_t missionNativeState{},engineDtBits{},rateBits{},intervalBits{},accumulatorBits{};
    std::uint8_t recordingFlag{},missionSingletonInitialized{};
};
enum RecordingRead : std::uint64_t {
    ReadEngine=1ULL<<0,ReadManager=1ULL<<1,ReadMissionScene=1ULL<<2,ReadRecordingFlag=1ULL<<3,
    ReadManagerState=1ULL<<4,ReadManagerScene=1ULL<<5,ReadFrameCount=1ULL<<6,ReadLastWritten=1ULL<<7,
    ReadAliveBegin=1ULL<<8,ReadAliveEnd=1ULL<<9,ReadOffsetBegin=1ULL<<10,ReadOffsetEnd=1ULL<<11,
    ReadFileObject=1ULL<<12,ReadFileHandle=1ULL<<13,ReadCurrentMission=1ULL<<14,ReadSingletonInitialized=1ULL<<15,
    ReadMissionNativeState=1ULL<<16,ReadEngineDt=1ULL<<17,ReadRate=1ULL<<18,ReadInterval=1ULL<<19,
    ReadAccumulator=1ULL<<20
};
inline constexpr std::uint64_t RequiredRecordingReads=(1ULL<<14)-1;
enum RecordingSaveFailure : std::uint32_t {
    BeforeUnreadable=1U<<0,BeforeNotEnabled=1U<<1,BeforeNotRecording=1U<<2,
    AfterUnreadable=1U<<3,AfterNotEnabled=1U<<4,MissionChanged=1U<<5,ManagerChanged=1U<<6,
    SceneChanged=1U<<7,AfterNotIdle=1U<<8,MissingFile=1U<<9,TooFewFrames=1U<<10,
    TooManyFrames=1U<<11,FrameCountChanged=1U<<12,WriterIncomplete=1U<<13,
    AliveFramesRemain=1U<<14,MissingOffsets=1U<<15,InvalidOffsetRange=1U<<16,OffsetCountMismatch=1U<<17
};
inline constexpr std::array<const wchar_t*,18> RecordingSaveFailureNames{{
    L"before_unreadable",L"before_recording_flag_not_one",L"before_state_not_recording",
    L"after_unreadable",L"after_recording_flag_not_one",L"mission_changed",L"manager_changed",
    L"scene_changed",L"after_state_not_idle",L"missing_ipo_file",L"fewer_than_two_frames",
    L"frame_count_exceeds_signed_range",L"frame_count_changed_during_stop",L"last_written_not_final_frame",
    L"alive_frames_not_drained",L"missing_offset_buffer",L"inverted_offset_range",L"offset_count_not_frame_count"
}};
inline bool CanBindRecording(const RecordingSnapshot& s) noexcept {
    return s.readable && s.recordingEnabled && s.mission && s.manager && s.file &&
           s.missionScene && s.missionScene==s.managerScene && s.state==1;
}
inline std::uint32_t RecordingSaveFailures(const RecordingSnapshot& before,const RecordingSnapshot& after,
                                          std::uintptr_t mission,std::uintptr_t manager,std::uintptr_t scene) noexcept {
    std::uint32_t failures{};
    const auto known=[](const RecordingSnapshot& s,std::uint64_t bits) noexcept {
        return s.readable || (s.readMask&bits)==bits;
    };
    if(!before.readable) failures|=BeforeUnreadable;
    if(known(before,ReadRecordingFlag) && !before.recordingEnabled) failures|=BeforeNotEnabled;
    if(known(before,ReadManagerState) && before.state!=1) failures|=BeforeNotRecording;
    if(!after.readable) failures|=AfterUnreadable;
    if(known(after,ReadRecordingFlag) && !after.recordingEnabled) failures|=AfterNotEnabled;
    if(!before.mission || before.mission!=mission || after.mission!=mission) failures|=MissionChanged;
    if((known(before,ReadManager) && (!before.manager || before.manager!=manager)) ||
       (known(after,ReadManager) && after.manager!=manager)) failures|=ManagerChanged;
    if((known(before,ReadMissionScene|ReadManagerScene) &&
        (!before.missionScene || before.missionScene!=before.managerScene || before.managerScene!=scene)) ||
       (known(after,ReadMissionScene|ReadManagerScene) && (after.managerScene!=scene || after.missionScene!=scene))) failures|=SceneChanged;
    if(known(after,ReadManagerState) && after.state!=0) failures|=AfterNotIdle;
    if((known(before,ReadFileHandle) && !before.file) || (known(after,ReadFileHandle) && !after.file)) failures|=MissingFile;
    if(known(after,ReadFrameCount) && after.frameCount<2) failures|=TooFewFrames;
    if(known(after,ReadFrameCount) && after.frameCount>INT32_MAX) failures|=TooManyFrames;
    if(known(before,ReadFrameCount) && known(after,ReadFrameCount) && after.frameCount!=before.frameCount) failures|=FrameCountChanged;
    if(known(after,ReadFrameCount|ReadLastWritten) && (after.frameCount==0 || after.frameCount>INT32_MAX ||
       after.lastWritten!=static_cast<std::int32_t>(after.frameCount-1))) failures|=WriterIncomplete;
    if(known(after,ReadAliveBegin|ReadAliveEnd) && after.aliveBegin!=after.aliveEnd) failures|=AliveFramesRemain;
    if(known(after,ReadOffsetBegin) && !after.offsetBegin) failures|=MissingOffsets;
    if(known(after,ReadOffsetBegin|ReadOffsetEnd)){
        if(after.offsetEnd<after.offsetBegin) failures|=InvalidOffsetRange;
        else if(known(after,ReadFrameCount) && (after.frameCount>INT32_MAX ||
                after.offsetEnd-after.offsetBegin!=after.frameCount*sizeof(std::uint64_t))) failures|=OffsetCountMismatch;
    }
    return failures;
}
struct ReplayUpdateSnapshot {
    RecordingReadinessSnapshot editorState;
    RecordingSnapshot missionState;
    std::uintptr_t editor{},ownerMission{},ownerManager{},ownerScene{};
    std::uint32_t constructorThread{},callerThread{},ownerThread{};
    bool threadConflict{},samplingMatchesOwner{},leaseMatchesGeneration{},retainedIdleLease{};
};
inline bool HasOwnedReplayUpdateIdentity(const ReplayUpdateSnapshot& s,std::uintptr_t base) noexcept {
    const auto& editor=s.editorState;
    return editor.active && editor.globalsReadable && editor.editorReadable && editor.managerReadable &&
        editor.engine && editor.application && editor.editor==s.editor && s.editor &&
        editor.editorVtable==base+EditorVtableRva && s.editor<=UINTPTR_MAX-0xC58 &&
        editor.manager==s.editor+0xC58 && editor.manager==s.ownerManager && s.ownerMission && s.ownerScene &&
        s.constructorThread && s.constructorThread==s.callerThread && s.ownerThread==s.callerThread &&
        !s.threadConflict && s.samplingMatchesOwner && s.leaseMatchesGeneration;
}
inline bool CanSuspendOwnedReplayUpdate(const ReplayUpdateSnapshot& s,std::uintptr_t base) noexcept {
    const auto& editor=s.editorState;
    const auto& mission=s.missionState;
    constexpr auto liveReads=ReadCurrentMission|ReadSingletonInitialized|ReadMissionNativeState;
    // A successfully bound recording retains an idle preview lease after stop:
    // native stop keeps the cache but does not establish a playback scene.
    // Loading real replay data (state2/3) resumes the unchanged update. Never
    // dereference a destroyed mission just to validate this idle lease.
    if(!HasOwnedReplayUpdateIdentity(s,base)) return false;
    if(editor.state==0) return s.retainedIdleLease;
    // Cancelling serialization ownership does not stop native recording. Keep
    // this separate preview lease until the bound live mission is gone, while
    // leaving the cancelled save owner cancelled.
    return editor.state==1 && CanBindRecording(mission) && (mission.readMask&liveReads)==liveReads &&
        mission.engine==editor.engine && mission.manager==s.ownerManager && mission.mission==s.ownerMission &&
        mission.currentMission==s.ownerMission && mission.missionSingletonInitialized==1 && mission.missionNativeState==2 &&
        mission.managerScene==s.ownerScene && mission.missionScene==s.ownerScene;
}
inline bool CanSaveRecording(const RecordingSnapshot& before,const RecordingSnapshot& after,
                             std::uintptr_t mission,std::uintptr_t manager,std::uintptr_t scene) noexcept {
    return RecordingSaveFailures(before,after,mission,manager,scene)==0;
}
inline bool ValidateCacheHeader(const std::array<std::uint8_t,22>& bytes,std::uint64_t frameCount,
                                std::uint64_t headerSize,std::uint64_t ipoSize) noexcept {
    std::uint64_t stored{}; std::memcpy(&stored,bytes.data()+14,8);
    return frameCount>=2 && frameCount<=INT32_MAX && std::memcmp(bytes.data(),"ReplayVersion",13)==0 &&
           bytes[13]==1 && stored==frameCount && headerSize>=22+12*frameCount && ipoSize>0;
}
// Engine copy constructor E09FD0 creates this complete 32-byte return object.
// Only the engine allocator may free data. No STL/string ABI crosses the DLL.
struct EngineStringResult {
    std::uintptr_t vtable{};
    char* data{};
    std::uint32_t length{},padding{},capacity{},encoding{};
};
static_assert(sizeof(EngineStringResult)==32 && offsetof(EngineStringResult,data)==8 &&
              offsetof(EngineStringResult,length)==0x10 && offsetof(EngineStringResult,capacity)==0x18,
              "Verified x64 rglString return layout required");
inline bool IsEngineStringLayout(const EngineStringResult& value,std::uintptr_t base) noexcept {
    return value.vtable==base+StringVtableRva && value.data && value.length>0 && value.length<32768 &&
           value.capacity>value.length && value.capacity<=0x100000;
}
inline bool IsAbsoluteCachePath(const wchar_t* path,std::size_t length) noexcept {
    if(!path || length<3) return false;
    const auto slash=[](wchar_t c){return c==L'\\' || c==L'/';};
    if(length>3 && slash(path[0]) && slash(path[1]) && !slash(path[2])) return true;
    return ((path[0]>=L'A' && path[0]<=L'Z') || (path[0]>=L'a' && path[0]<=L'z')) &&
           path[1]==L':' && slash(path[2]);
}
} // namespace bar
