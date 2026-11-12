#include "../../Source/Native/ReplayPatchPolicy.h"
#include <cstdlib>
#include <iostream>
#include <string>
namespace {
void Check(bool condition, const char* name) {
    if (!condition) { std::cerr << "FAIL: " << name << '\n'; std::exit(1); }
}
void TestReplayUpdatePolicy() {
    using namespace bar;
    constexpr std::uintptr_t base=0x180000000;
    ReplayUpdateSnapshot owned;
    owned.editorState={true,true,true,true,true,0x1000,0x2000,0x3C58,0x3000,base+EditorVtableRva,1};
    owned.editor=0x3000; owned.ownerMission=0x5000; owned.ownerManager=0x3C58; owned.ownerScene=0x6000;
    owned.constructorThread=owned.callerThread=owned.ownerThread=42;
    owned.samplingMatchesOwner=owned.leaseMatchesGeneration=true;
    auto& mission=owned.missionState;
    mission.readable=mission.recordingEnabled=true; mission.mission=owned.ownerMission;
    mission.manager=owned.ownerManager; mission.missionScene=mission.managerScene=owned.ownerScene;
    mission.file=0x7000; mission.state=1; mission.frameCount=1; mission.engine=owned.editorState.engine;
    mission.currentMission=owned.ownerMission; mission.missionSingletonInitialized=1; mission.missionNativeState=2;
    constexpr auto liveReads=ReadCurrentMission|ReadSingletonInitialized|ReadMissionNativeState;
    mission.readMask=RequiredRecordingReads|liveReads;
    Check(CanSuspendOwnedReplayUpdate(owned,base),"actual crash shape: first frame of exact bound recording suspends editor playback update");
    auto zero=owned; zero.missionState.frameCount=0;
    Check(CanSuspendOwnedReplayUpdate(zero,base),"new bound recording is guarded before its first native sample");
    auto idle=owned; idle.editorState.state=0; idle.editorState.ownerPending=false;
    idle.retainedIdleLease=true; idle.missionState={};
    Check(CanSuspendOwnedReplayUpdate(idle,base),"retained idle cache lease is valid without reading a destroyed mission");
    auto noIdleLease=idle; noIdleLease.retainedIdleLease=false;
    Check(!CanSuspendOwnedReplayUpdate(noIdleLease,base),"idle editor without retained binding lease keeps original update");
    for(std::uint32_t state=2;state<=4;++state){
        auto normal=owned; normal.editorState.state=state; normal.retainedIdleLease=true;
        Check(!CanSuspendOwnedReplayUpdate(normal,base),"playback render and unknown states always keep original update");
    }
    const auto rejectsBoth=[&](auto change,const char* name){
        auto live=owned, stopped=idle; change(live); change(stopped);
        Check(!CanSuspendOwnedReplayUpdate(live,base) && !CanSuspendOwnedReplayUpdate(stopped,base),name);
    };
    rejectsBoth([](auto& s){s.editorState.active=false;},"inactive bridge never suspends live or idle update");
    rejectsBoth([](auto& s){s.editorState.globalsReadable=false;},"unreadable globals cannot authorize a cache lease");
    rejectsBoth([](auto& s){s.editorState.editorReadable=false;},"unreadable editor cannot authorize a cache lease");
    rejectsBoth([](auto& s){s.editorState.managerReadable=false;},"unreadable manager cannot authorize a cache lease");
    rejectsBoth([](auto& s){s.editorState.engine=0;},"missing engine keeps original update");
    rejectsBoth([](auto& s){s.editorState.application=0;},"missing editor application keeps original update");
    rejectsBoth([](auto& s){s.editorState.editorVtable=0;},"unverified editor type keeps original update");
    rejectsBoth([](auto& s){s.editorState.editor+=8;},"global editor replacement invalidates lease identity");
    rejectsBoth([](auto& s){s.editor+=8;},"different periodic-update object cannot consume a valid lease");
    rejectsBoth([](auto& s){s.editor=s.editorState.editor=0;},"null update object cannot consume a lease");
    rejectsBoth([](auto& s){s.editorState.manager+=8;},"manager outside embedded editor slot keeps original update");
    rejectsBoth([](auto& s){s.ownerManager+=8;},"foreign recording manager cannot suppress editor update");
    rejectsBoth([](auto& s){s.ownerMission=0;},"empty mission owner cannot create an idle or live lease");
    rejectsBoth([](auto& s){s.ownerScene=0;},"empty scene owner cannot create an idle or live lease");
    rejectsBoth([](auto& s){s.constructorThread=0;},"missing constructor-thread witness keeps original update");
    rejectsBoth([](auto& s){s.callerThread=0;},"missing caller-thread identity keeps original update");
    rejectsBoth([](auto& s){++s.constructorThread;},"foreign constructor thread keeps original update");
    rejectsBoth([](auto& s){++s.ownerThread;},"foreign bound-owner thread keeps original update");
    rejectsBoth([](auto& s){s.threadConflict=true;},"conflicting thread witnesses keep original update");
    rejectsBoth([](auto& s){s.samplingMatchesOwner=false;},"unprepared or stale sampler keeps original update");
    rejectsBoth([](auto& s){s.leaseMatchesGeneration=false;},"recreated editor at the same address invalidates old generation lease");
    rejectsBoth([](auto& s){s.editor=s.editorState.editor=UINTPTR_MAX-0x100;s.editorState.manager=s.ownerManager=0xB58;},
                "embedded manager arithmetic cannot wrap into a lease");
    auto notPending=owned; notPending.editorState.ownerPending=false;
    Check(CanSuspendOwnedReplayUpdate(notPending,base),"canceling save ownership does not prematurely resume playback against a live recording");
    for(const auto bit:{ReadCurrentMission,ReadSingletonInitialized,ReadMissionNativeState}){
        auto unread=owned; unread.missionState.readMask&=~static_cast<std::uint64_t>(bit);
        Check(unread.missionState.readable && !CanSuspendOwnedReplayUpdate(unread,base),
              "readable flag cannot replace individual live mission provenance bits");
    }
    const auto rejectsLive=[&](auto change,const char* name){auto s=owned;change(s.missionState);Check(!CanSuspendOwnedReplayUpdate(s,base),name);};
    rejectsLive([](auto& s){s.readable=false;},"unreadable live owner cannot suppress update");
    rejectsLive([](auto& s){s.recordingEnabled=false;},"ordinary mission cannot suppress update");
    rejectsLive([](auto& s){s.state=0;},"stopped mission snapshot cannot authorize state1 suspension");
    rejectsLive([](auto& s){s.file=0;},"uninitialized live recorder cannot suppress update");
    rejectsLive([](auto& s){++s.engine;},"live mission from another engine cannot suppress update");
    rejectsLive([](auto& s){++s.manager;},"live mission from another recorder cannot suppress update");
    rejectsLive([](auto& s){++s.mission;},"replaced live mission cannot suppress update");
    rejectsLive([](auto& s){++s.currentMission;},"current mission singleton must still name the bound owner");
    rejectsLive([](auto& s){s.missionSingletonInitialized=0;},"uninitialized current mission singleton keeps original update");
    rejectsLive([](auto& s){s.missionSingletonInitialized=2;},"singleton witness must equal one exactly");
    rejectsLive([](auto& s){s.missionNativeState=1;},"ending native mission cannot extend live recording lease");
    rejectsLive([](auto& s){++s.missionScene;},"different mission scene keeps original update");
    rejectsLive([](auto& s){++s.managerScene;},"different recorder scene keeps original update");
}
}
int main() {
    using namespace bar;
    TestReplayUpdatePolicy();
    Check(FingerprintMetadata(0x8664,0x20B,NativeTimestamp,NativeImageSize,NativeFileSize), "supported metadata");
    Check(!FingerprintMetadata(0x8664,0x20B,NativeTimestamp+1,NativeImageSize,NativeFileSize), "timestamp mismatch");
    Check(!FingerprintMetadata(0x14C,0x10B,NativeTimestamp,NativeImageSize,NativeFileSize), "wrong architecture");
    Check(!FingerprintMetadata(0x8664,0x20B,NativeTimestamp,NativeImageSize+1,NativeFileSize), "image mismatch");
    Check(!FingerprintMetadata(0x8664,0x20B,NativeTimestamp,NativeImageSize,NativeFileSize-1), "file size mismatch");
    Check(FingerprintDigest(NativeSha256,64), "digest match");
    auto badHash = std::string(NativeSha256); badHash[63] = '0';
    Check(!FingerprintDigest(badHash.data(),badHash.size()), "digest mismatch");
    Check(!FingerprintDigest(NativeSha256,63) && !FingerprintDigest(nullptr,64), "digest truncated/null");
    constexpr std::uintptr_t base = 0x180000000;
    ReplaySnapshot frame{true,base+EditorVtableRva,0x10000,0,2};
    Check(EvaluateReplay(frame,base)==ReplayDecision::Allow, "two frame valid replay");
    frame.endExclusive=1; Check(EvaluateReplay(frame,base)==ReplayDecision::InvalidFrames, "single frame cannot render range");
    frame.endExclusive=0; Check(EvaluateReplay(frame,base)==ReplayDecision::InvalidFrames, "empty range");
    frame.endExclusive=INT32_MIN; Check(EvaluateReplay(frame,base)==ReplayDecision::InvalidFrames, "end decrement cannot overflow");
    frame.start=-1; frame.endExclusive=30; Check(EvaluateReplay(frame,base)==ReplayDecision::InvalidFrames, "negative start");
    frame.start=20; frame.endExclusive=10; Check(EvaluateReplay(frame,base)==ReplayDecision::InvalidFrames, "inverted range");
    frame.start=0; frame.scene=0; Check(EvaluateReplay(frame,base)==ReplayDecision::MissingScene, "null scene dominates valid frame count");
    frame.scene=0x10000; frame.vtable=0; Check(EvaluateReplay(frame,base)==ReplayDecision::WrongObject, "wrong this object");
    frame.readable=false; Check(EvaluateReplay(frame,base)==ReplayDecision::Unreadable, "unreadable editor fields");
    for (const auto& site : AddClipSites) {
        auto out=site.expected;
        const auto stub=base+0x02000000;
        Check(EncodeGuardCall(site,base,stub,site.expected,out), "encode validated call");
        const auto offset=site.callRva-site.blockRva;
        std::int32_t rel{}; std::memcpy(&rel,out.data()+offset+1,4);
        Check(base+site.callRva+5+rel==stub, "guard branch reaches stub");
        for (std::size_t i=0;i<16;++i) if(i<offset+1 || i>=offset+5) Check(out[i]==site.expected[i], "neighbor instruction preserved");
        auto changed=site.expected; changed[offset+1]^=1; const auto before=out;
        Check(!EncodeGuardCall(site,base,stub,changed,out) && out==before, "mismatch fails without preparing write");
        Check(!EncodeGuardCall(site,base,base+site.callRva+5+0x80000000ULL,site.expected,out), "out of range guard rejected");
    }
    {
        auto out=FinalizeSite.expected;
        Check(EncodeAuditedCall(FinalizeSite,StopRecordingRva,base,base+0x02001000,FinalizeSite.expected,out),"finalize stop call encodes within aligned block");
        std::int32_t branch{}; std::memcpy(&branch,out.data()+5,4);
        Check(base+FinalizeSite.callRva+5+branch==base+0x02001000,"finalize wrapper target");
        for(std::size_t i=0;i<16;++i) if(i<5 || i>8) Check(out[i]==FinalizeSite.expected[i],"finalize neighboring cleanup instruction preserved");
        Check(!EncodeAuditedCall(FinalizeSite,AddClipRva,base,base+0x02001000,FinalizeSite.expected,out),"wrong original target fails closed");
        auto altered=FinalizeSite.expected; altered[15]^=1;
        Check(!EncodeAuditedCall(FinalizeSite,StopRecordingRva,base,base+0x02001000,altered,out),"finalize neighborhood mismatch rejected");
    }
    {
        Check(ReplayUpdateSite.callRva==0xB0D07 && ReplayUpdateSite.blockRva==0xB0D00 && ReplayUpdateRva==0xEA3370,
              "periodic update uses exact observed crash caller and original target");
        auto out=ReplayUpdateSite.expected;
        constexpr std::uintptr_t stub=base+0x02002000;
        Check(EncodeAuditedCall(ReplayUpdateSite,ReplayUpdateRva,base,stub,ReplayUpdateSite.expected,out),
              "periodic update caller encodes a guarded call in its audited aligned block");
        constexpr auto offset=0xB0D07-0xB0D00;
        std::int32_t branch{};std::memcpy(&branch,out.data()+offset+1,4);
        Check(base+ReplayUpdateSite.callRva+5+branch==stub,"periodic update branch reaches wrapper stub");
        for(std::size_t i=0;i<out.size();++i) if(i<offset+1 || i>=offset+5)
            Check(out[i]==ReplayUpdateSite.expected[i],"periodic update preserves float-dt setup and following application instruction");
        const auto before=out;
        Check(!EncodeAuditedCall(ReplayUpdateSite,AddClipRva,base,stub,ReplayUpdateSite.expected,out) && out==before,
              "wrong original update target cannot prepare any write");
        for(std::size_t i=0;i<ReplayUpdateSite.expected.size();++i){
            auto altered=ReplayUpdateSite.expected;altered[i]^=1;
            Check(!EncodeAuditedCall(ReplayUpdateSite,ReplayUpdateRva,base,stub,altered,out) && out==before,
                  "every original update neighborhood byte is mandatory and mismatch preserves output");
        }
        Check(!EncodeAuditedCall(ReplayUpdateSite,ReplayUpdateRva,base,base+ReplayUpdateSite.callRva+5+0x80000000ULL,
                                ReplayUpdateSite.expected,out) && out==before,
              "out of range periodic update guard fails without preparing a write");
    }
    RecordingReadinessSnapshot ready{true,true,true,true,false,0x1000,0x2000,0x3C58,0x3000,base+EditorVtableRva,0};
    Check(EvaluateRecordingReady(ready,base)==RecordingReadiness::Ready,"exact initialized idle editor manager ready");
    {
        SamplingRate rate;
        Check(MakeSamplingRate(60.0f,rate) && rate.fpsBits==0x42700000 && rate.intervalBits==0x3C888889,
              "60 FPS and reciprocal use the audited float32 bit patterns");
        Check(MakeSamplingRate(1.0f,rate) && rate.fpsBits==0x3F800000 && rate.intervalBits==0x3F800000,
              "lower sampling-rate boundary is inclusive");
        Check(MakeSamplingRate(240.0f,rate) && rate.fpsBits==0x43700000 && rate.intervalBits==0x3B888889,
              "upper sampling-rate boundary is inclusive");
        Check(MakeSamplingRate(59.94f,rate),"finite fractional FPS within the documented range is accepted");
        const float invalidRates[]={0.0f,-0.0f,-1.0f,0.99999994f,240.00002f,
            (std::numeric_limits<float>::min)(),(std::numeric_limits<float>::max)(),
            std::numeric_limits<float>::quiet_NaN(),std::numeric_limits<float>::infinity(),
            -std::numeric_limits<float>::infinity()};
        for(const auto invalid:invalidRates){
            rate={0x12345678,0x87654321};
            Check(!MakeSamplingRate(invalid,rate) && rate.fpsBits==0x12345678 && rate.intervalBits==0x87654321,
                  "invalid sampling rate is rejected without publishing a result");
        }
        Check(CanPrepareRecording(ready,base,42,42,false),"ready exact editor on witnessed constructor thread can prepare");
        Check(!CanPrepareRecording(ready,base,0,42,false),"missing constructor thread cannot authorize a write");
        Check(!CanPrepareRecording(ready,base,42,0,false),"zero caller thread cannot authorize a write");
        Check(!CanPrepareRecording(ready,base,42,43,false),"different caller thread cannot authorize a write");
        Check(!CanPrepareRecording(ready,base,42,42,true),"conflicting constructor witnesses cannot authorize a write");
        for(unsigned scenario=0;scenario<12;++scenario){
            auto blocked=ready;
            switch(scenario){
            case 0:blocked.active=false;break;
            case 1:blocked.globalsReadable=false;break;
            case 2:blocked.engine=0;break;
            case 3:blocked.application=0;break;
            case 4:blocked.manager=0;break;
            case 5:blocked.editor=0;break;
            case 6:blocked.editorReadable=false;break;
            case 7:blocked.editorVtable=0;break;
            case 8:blocked.manager=ready.manager+8;break;
            case 9:blocked.managerReadable=false;break;
            case 10:blocked.state=1;break;
            case 11:blocked.ownerPending=true;break;
            }
            Check(!CanPrepareRecording(blocked,base,42,42,false),"every readiness refusal also denies sampling mutation");
        }
        for(std::uint32_t state=2;state<=3;++state){
            auto blocked=ready; blocked.state=state;
            Check(!CanPrepareRecording(blocked,base,42,42,false),"playback and rendering cannot be reconfigured");
        }
        auto overflow=ready; overflow.editor=UINTPTR_MAX-0x100; overflow.manager=0xB58;
        Check(!CanPrepareRecording(overflow,base,42,42,false),"editor ownership calculation cannot wrap");
    }
    auto unavailable=ready; unavailable.active=false; Check(EvaluateRecordingReady(unavailable,base)==RecordingReadiness::Inactive,"inactive host not ready");
    unavailable=ready; unavailable.manager=0; Check(EvaluateRecordingReady(unavailable,base)==RecordingReadiness::MissingManager,"missing replay manager blocks record before initialization");
    unavailable=ready; unavailable.editor=0; Check(EvaluateRecordingReady(unavailable,base)==RecordingReadiness::MissingEditor,"missing editor blocks recording");
    unavailable=ready; unavailable.editorVtable=0; Check(EvaluateRecordingReady(unavailable,base)==RecordingReadiness::WrongEditor,"wrong editor vtable rejected");
    unavailable=ready; unavailable.manager=0x9000; Check(EvaluateRecordingReady(unavailable,base)==RecordingReadiness::WrongOwner,"foreign manager owner rejected");
    unavailable=ready; unavailable.state=1; Check(EvaluateRecordingReady(unavailable,base)==RecordingReadiness::Busy,"recording manager busy");
    unavailable.state=2; Check(EvaluateRecordingReady(unavailable,base)==RecordingReadiness::Busy,"playback manager busy");
    unavailable.state=3; Check(EvaluateRecordingReady(unavailable,base)==RecordingReadiness::Busy,"render manager busy");
    unavailable=ready; unavailable.ownerPending=true; Check(EvaluateRecordingReady(unavailable,base)==RecordingReadiness::OwnerPending,"pending owner blocks new recording");
    unavailable=ready; unavailable.managerReadable=false; Check(EvaluateRecordingReady(unavailable,base)==RecordingReadiness::Unreadable,"unreadable manager rejected");
    unavailable=ready; unavailable.globalsReadable=false; Check(EvaluateRecordingReady(unavailable,base)==RecordingReadiness::HostUnavailable,"unreadable globals rejected");
    RecordingSnapshot before{true,true,0x1000,0x2000,0x3000,0x3000,0x4000,1,20,-1,0x5000,0x5050,0x6000,0x6000};
    Check(CanBindRecording(before),"initialized owner can bind");
    auto after=before; after.state=0; after.lastWritten=19; after.aliveEnd=after.aliveBegin; after.offsetEnd=after.offsetBegin+160;
    Check(CanSaveRecording(before,after,0x1000,0x2000,0x3000),"exact owner and fully flushed frames save");
    Check(RecordingSaveFailures(before,after,0x1000,0x2000,0x3000)==0,"successful flush has no diagnostic failures");
    Check(!CanSaveRecording(before,after,0x1001,0x2000,0x3000),"different mission cannot save");
    auto bad=after; bad.manager=0x2001; Check(!CanSaveRecording(before,bad,0x1000,0x2000,0x3000),"replaced manager rejected");
    bad=after; bad.managerScene=0; Check(!CanSaveRecording(before,bad,0x1000,0x2000,0x3000),"destroyed scene rejected");
    bad=after; bad.state=1; Check(!CanSaveRecording(before,bad,0x1000,0x2000,0x3000),"recording still active rejected");
    bad=after; bad.lastWritten=18; Check(!CanSaveRecording(before,bad,0x1000,0x2000,0x3000),"pending final frame rejected");
    bad=after; bad.aliveEnd+=4; Check(!CanSaveRecording(before,bad,0x1000,0x2000,0x3000),"undrained alive frames rejected");
    bad=after; bad.offsetEnd-=8; Check(!CanSaveRecording(before,bad,0x1000,0x2000,0x3000),"offset count mismatch rejected");
    bad=after; bad.frameCount=1; Check(!CanSaveRecording(before,bad,0x1000,0x2000,0x3000),"one frame not a renderable clip");
    bad=before; bad.recordingEnabled=false; Check(!CanBindRecording(bad),"ordinary mission is not a recording owner");
    bad=before; bad.readable=false; Check(!CanBindRecording(bad),"unreadable mission rejected");
    {
        auto empty=after; empty.frameCount=0; empty.lastWritten=-1; empty.offsetBegin=empty.offsetEnd=0;
        const auto failures=RecordingSaveFailures(before,empty,0x1000,0x2000,0x3000);
        Check((failures&(TooFewFrames|FrameCountChanged|WriterIncomplete|MissingOffsets))==
              (TooFewFrames|FrameCountChanged|WriterIncomplete|MissingOffsets),"empty final snapshot reports every independent failure");
        Check(!CanSaveRecording(before,empty,0x1000,0x2000,0x3000),"diagnostics do not permit empty cache serialization");
        auto changed=before; changed.state=0; changed.recordingEnabled=false; changed.readable=false;
        changed.readMask=ReadManagerState|ReadRecordingFlag;
        Check((RecordingSaveFailures(changed,after,0x1000,0x2000,0x3000)&
               (BeforeUnreadable|BeforeNotEnabled|BeforeNotRecording))==
              (BeforeUnreadable|BeforeNotEnabled|BeforeNotRecording),"before read flag and state failures remain distinct");
        auto inverted=after; inverted.offsetEnd=inverted.offsetBegin-8;
        Check((RecordingSaveFailures(before,inverted,0x1000,0x2000,0x3000)&InvalidOffsetRange)!=0,
              "inverted offsets diagnosed without unsigned-size underflow");
        auto missing=after; missing.file=0; missing.readable=false; missing.readMask=ReadFileHandle;
        Check((RecordingSaveFailures(before,missing,0x1000,0x2000,0x3000)&(AfterUnreadable|MissingFile))==
              (AfterUnreadable|MissingFile),"failed trailing FILE read does not mask independent diagnosis");
        auto unread=after; unread.readable=false; unread.readMask=0; unread.frameCount=0;
        const auto unreadFailures=RecordingSaveFailures(before,unread,0x1000,0x2000,0x3000);
        Check((unreadFailures&AfterUnreadable)!=0 && (unreadFailures&TooFewFrames)==0,
              "unknown frame count is not falsely reported as measured zero");
        // Diagnostic gates are observations, not added or relaxed serialization
        // prerequisites. The exact existing owner/flush policy still decides.
        auto observed=after; observed.readMask=ReadFrameCount; observed.intervalBits=0x7FC00000;
        observed.currentMission=0; observed.missionNativeState=0;
        Check(CanSaveRecording(before,observed,0x1000,0x2000,0x3000),"optional sample diagnostics do not change the established save policy");
        const auto oldPolicy=[](const RecordingSnapshot& a,const RecordingSnapshot& b){
            if(!CanBindRecording(a) || !b.readable || !b.recordingEnabled || a.mission!=0x1000 || b.mission!=0x1000 ||
               a.manager!=0x2000 || b.manager!=0x2000 || a.managerScene!=0x3000 || b.managerScene!=0x3000 || b.missionScene!=0x3000 ||
               b.state!=0 || !b.file || b.frameCount<2 || b.frameCount>INT32_MAX || b.frameCount!=a.frameCount ||
               b.lastWritten!=static_cast<std::int32_t>(b.frameCount-1) || b.aliveBegin!=b.aliveEnd || !b.offsetBegin ||
               b.offsetEnd<b.offsetBegin) return false;
            return b.offsetEnd-b.offsetBegin==b.frameCount*sizeof(std::uint64_t);
        };
        for(unsigned i=0;i<19;++i){
            auto a=before,b=after;
            switch(i){
            case 0:a.readable=false;break;case 1:a.recordingEnabled=false;break;case 2:a.state=0;break;
            case 3:a.mission=0;break;case 4:a.manager=0;break;case 5:a.missionScene=0;break;case 6:a.file=0;break;
            case 7:b.readable=false;break;case 8:b.recordingEnabled=false;break;case 9:b.mission=0;break;
            case 10:b.manager=0;break;case 11:b.missionScene=0;break;case 12:b.managerScene=0;break;
            case 13:b.state=1;break;case 14:b.file=0;break;case 15:b.frameCount=UINT64_MAX;break;
            case 16:b.lastWritten=18;break;case 17:b.aliveEnd+=4;break;case 18:b.offsetEnd-=8;break;
            }
            Check(CanSaveRecording(a,b,0x1000,0x2000,0x3000)==oldPolicy(a,b),"all previous guard failures preserve refusal semantics");
        }
    }
    std::array<std::uint8_t,22> header{}; std::memcpy(header.data(),"ReplayVersion",13); header[13]=1;
    std::uint64_t frames=20; std::memcpy(header.data()+14,&frames,8);
    Check(ValidateCacheHeader(header,20,262,1),"version-1 cache prefix and minimum frame table");
    Check(!ValidateCacheHeader(header,21,1000,1),"header count mismatch");
    Check(!ValidateCacheHeader(header,20,261,1),"truncated offset/count table");
    Check(!ValidateCacheHeader(header,20,262,0),"empty IPO rejected");
    header[13]=2; Check(!ValidateCacheHeader(header,20,262,1),"unsupported cache version rejected");
    header[13]=1; header[0]^=1; Check(!ValidateCacheHeader(header,20,262,1),"wrong cache magic rejected");
    EngineStringResult stringValue{base+StringVtableRva,reinterpret_cast<char*>(0x10000),20,0,32,0};
    Check(IsEngineStringLayout(stringValue,base),"verified string layout can be released");
    stringValue.vtable=0; Check(!IsEngineStringLayout(stringValue,base),"wrong original vtable is not forged");
    stringValue.vtable=base+StringVtableRva; stringValue.capacity=20;
    Check(!IsEngineStringLayout(stringValue,base),"capacity must include NUL");
    stringValue.capacity=0x100001; Check(!IsEngineStringLayout(stringValue,base),"implausible allocation is not released");
    Check(IsAbsoluteCachePath(L"C:/Replays/0",12),"absolute native cache path");
    Check(IsAbsoluteCachePath(L"\\\\server\\share",14),"UNC native cache path");
    Check(!IsAbsoluteCachePath(L"Replays/0",9),"CWD relative cache rejected");
    Check(!IsAbsoluteCachePath(L"C:Replays/0",11),"drive-relative cache rejected");
    Check(!IsAbsoluteCachePath(L"$BASE/Replays/0",15),"virtual cache path rejected");
    Check(IsSlotRewrite(base,base+SlotCallerReturnRva,base+SlotLiteralRva), "exact slot call");
    Check(!IsSlotRewrite(base,base+SlotCallerReturnRva+1,base+SlotLiteralRva), "other qFlag caller unchanged");
    Check(!IsSlotRewrite(base,base+SlotCallerReturnRva,base+0x1479660), "signal unchanged");
    Check(std::strcmp(FixedSlot,"1on_keyframe_added(float, float, float, float)")==0, "four parameter receiver");
    Check(std::strcmp(OriginalSignal,"2keyframe_added_internal(float, float, float, float, bool)")==0, "five parameter signal retained");
    std::cout << "PASS: fingerprint, guard decisions, exact slot scope, audited patch encodings, owner/flush/readiness policy, float32 sampling bounds, live/idle recording preview leases and provenance/thread/generation guards, and cache header validation\n";
}
