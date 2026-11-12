// Included inside namespace bar, after ReadAt/ReadValue/CheckBytes and active.
// No engine calls, Qt access, hooks, allocations, or writes to game objects.
// Caller: EditorDirectorScript.OnEditorTick with MBEditor.GetEditorSceneView().Pointer.
namespace editor_camera_bridge {
constexpr std::uintptr_t SceneViewVtableRva=0x13D6128;
constexpr std::uintptr_t SceneViewDestructorRva=0x647710;
constexpr std::uintptr_t CameraUpOffset=0x900;
constexpr std::uintptr_t CameraPositionOffset=0x910;
constexpr std::uintptr_t EditorSceneViewHolderRva=0x18EADE8;
constexpr std::uintptr_t RequiredImageSpan=EditorSceneViewHolderRva+sizeof(std::uintptr_t);

constexpr std::array<std::uint8_t,44> CameraGetFrameCode{{
    0x0F,0x10,0x81,0xD0,0x00,0x00,0x00,0x0F,0x11,0x02,0x0F,0x10,0x89,0xE0,0x00,0x00,
    0x00,0x0F,0x11,0x4A,0x10,0x0F,0x10,0x81,0xF0,0x00,0x00,0x00,0x0F,0x11,0x42,0x20,
    0x0F,0x10,0x89,0x00,0x01,0x00,0x00,0x0F,0x11,0x4A,0x30,0xC3,
}};
constexpr std::array<std::uint8_t,15> CameraGetFrameRegistration{{
    0x48,0x8D,0x15,0x81,0x9B,0x29,0x00,0xB9,0x0E,0x00,0x00,0x00,0xFF,0x53,0x70,
}};
constexpr std::array<std::uint8_t,20> SceneViewSetCameraRegistration{{
    0x4C,0x8D,0x05,0xDA,0x13,0x31,0x00,0xBA,0x88,0x04,0x00,0x00,0x48,0x8B,0xCB,0xE8,
    0xCD,0x1D,0x00,0x00,
}};
constexpr std::array<std::uint8_t,149> SceneViewCameraCopyCode{{
    0x48,0x8D,0x87,0x20,0x08,0x00,0x00,0x48,0x8D,0x4B,0x10,0xBA,0x02,0x00,0x00,0x00,
    0x0F,0x1F,0x40,0x00,0x66,0x0F,0x1F,0x84,0x00,0x00,0x00,0x00,0x00,0x0F,0x10,0x01,
    0x0F,0x11,0x00,0x0F,0x10,0x49,0x10,0x0F,0x11,0x48,0x10,0x0F,0x10,0x41,0x20,0x0F,
    0x11,0x40,0x20,0x0F,0x10,0x49,0x30,0x0F,0x11,0x48,0x30,0x0F,0x10,0x41,0x40,0x0F,
    0x11,0x40,0x40,0x0F,0x10,0x49,0x50,0x0F,0x11,0x48,0x50,0x0F,0x10,0x41,0x60,0x0F,
    0x11,0x40,0x60,0x48,0x8D,0x80,0x80,0x00,0x00,0x00,0x0F,0x10,0x49,0x70,0x0F,0x11,
    0x48,0xF0,0x48,0x8D,0x89,0x80,0x00,0x00,0x00,0x48,0x83,0xEA,0x01,0x75,0xAE,0x0F,
    0x10,0x01,0x0F,0x11,0x00,0x0F,0x10,0x49,0x10,0x0F,0x11,0x48,0x10,0x0F,0x10,0x41,
    0x20,0x0F,0x11,0x40,0x20,0x0F,0x10,0x49,0x30,0x0F,0x11,0x48,0x30,0x0F,0x10,0x41,
    0x40,0x0F,0x11,0x40,0x40,
}};
constexpr std::array<std::uint8_t,10> SceneViewIdentityCode{{
    0x48,0x8D,0x05,0x96,0xEE,0xD8,0x00,0x48,0x89,0x03,
}};
constexpr std::array<std::uint8_t,10> EditorSceneViewGetterCode{{
    0x48,0x8B,0x05,0x03,0xB4,0xBE,0x00,0x48,0x8B,0x08,
}};
constexpr std::array<std::uint8_t,18> EditorSceneViewRegistration{{
    0x48,0x8D,0x15,0x99,0x3B,0xFF,0xFF,0xB9,0x75,0x01,0x00,0x00,0xFF,0x93,0x08,0x01,
    0x00,0x00,
}};
std::atomic<std::uintptr_t> validatedNativeBase{0};

struct CameraSample {
    std::array<float,3> position{};
    std::array<float,3> up{};
};

bool ReadSample(std::uintptr_t sceneView,CameraSample& result) noexcept {
    return ReadAt(sceneView+CameraPositionOffset,result.position.data(),sizeof(result.position)) &&
        ReadAt(sceneView+CameraUpOffset,result.up.data(),sizeof(result.up));
}

bool ReadEditorViewOwner(std::uintptr_t& holder,std::uintptr_t& view) noexcept {
    // MBEditor.GetEditorSceneView id373 -> CFF2B0 -> CFF9C0 performs this same pair.
    return ReadValue(nativeBase+EditorSceneViewHolderRva,holder) && holder && ReadValue(holder,view) && view;
}

bool SampleIsValid(const CameraSample& sample) noexcept {
    double lengthSquared=0;
    for(std::size_t index=0;index<3;++index){
        if(!std::isfinite(sample.position[index]) || !std::isfinite(sample.up[index])) return false;
        lengthSquared+=static_cast<double>(sample.up[index])*sample.up[index];
    }
    // Defensive finite/nonzero direction check; no guessed camera scale or normalization.
    return lengthSquared>1.0e-12;
}

bool ReadCamera(std::uintptr_t sceneView,std::array<float,6>& result) noexcept {
    const auto base=nativeBase;
    if(!active.load(std::memory_order_acquire) || !base ||
       validatedNativeBase.load(std::memory_order_acquire)!=base ||
       base>UINTPTR_MAX-RequiredImageSpan || !sceneView ||
       sceneView>UINTPTR_MAX-CameraPositionOffset-sizeof(std::array<float,3>)) return false;
    std::uintptr_t firstOwner{},lastOwner{},firstView{},lastView{},firstVtable{},lastVtable{};
    if(!ReadEditorViewOwner(firstOwner,firstView) || firstView!=sceneView ||
       !ReadValue(sceneView,firstVtable) || firstVtable!=base+SceneViewVtableRva) return false;
    CameraSample first{},second{};
    if(!ReadSample(sceneView,first) || !ReadSample(sceneView,second) ||
       !ReadValue(sceneView,lastVtable) || firstVtable!=lastVtable ||
       !ReadEditorViewOwner(lastOwner,lastView) || firstOwner!=lastOwner || lastView!=sceneView ||
       first.position!=second.position || first.up!=second.up || !SampleIsValid(first)) return false;
    for(std::size_t index=0;index<3;++index){
        result[index]=first.position[index];
        result[index+3]=-first.up[index]; // Current Camera.Direction getter = -Frame.rotation.u.
    }
    return true;
}

bool WritableOutput(float* output) noexcept {
    const auto address=reinterpret_cast<std::uintptr_t>(output);
    constexpr auto size=sizeof(std::array<float,6>);
    if(!address || address>UINTPTR_MAX-size || address%alignof(float)) return false;
    MEMORY_BASIC_INFORMATION page{};
    if(VirtualQuery(output,&page,sizeof(page))!=sizeof(page) || page.State!=MEM_COMMIT ||
       (page.Protect&(PAGE_GUARD|PAGE_NOACCESS))) return false;
    const auto protection=page.Protect&0xFF;
    if(protection!=PAGE_READWRITE && protection!=PAGE_WRITECOPY) return false;
    const auto region=reinterpret_cast<std::uintptr_t>(page.BaseAddress);
    return address>=region && address-region<=page.RegionSize &&
        size<=page.RegionSize-(address-region);
}

// Caller owns a stable writable float[6] for the duration of this synchronous call.
// The SEH boundary also rejects a revoked output page without leaking a native AV.
bool CommitOutput(float* output,const std::array<float,6>& value) noexcept {
    __try { std::memcpy(output,value.data(),sizeof(value)); return true; }
    __except(EXCEPTION_EXECUTE_HANDLER) { return false; }
}
} // namespace editor_camera_bridge

// Must be called AFTER the full native PE/SHA fingerprint passes and BEFORE patches.
// This validates only bytes and relocated vtable identity; it never activates the host.
bool ValidateEditorCameraBridge() noexcept {
    using namespace editor_camera_bridge;
    validatedNativeBase.store(0,std::memory_order_release);
    if(!nativeBase || nativeBase>UINTPTR_MAX-RequiredImageSpan) return false;
    std::uintptr_t destructor{};
    if(!CheckBytes(0x94C310,CameraGetFrameCode) ||
       !CheckBytes(0x6B2788,CameraGetFrameRegistration) ||
       !CheckBytes(0x6B711F,SceneViewSetCameraRegistration) ||
       !CheckBytes(0x9C85A3,SceneViewCameraCopyCode) ||
       !CheckBytes(0x64728B,SceneViewIdentityCode) ||
       !CheckBytes(0xCFF9DE,EditorSceneViewGetterCode) ||
       !CheckBytes(0xD0B710,EditorSceneViewRegistration) ||
       !ReadValue(nativeBase+SceneViewVtableRva,destructor) ||
       destructor!=nativeBase+SceneViewDestructorRva) return false;
    validatedNativeBase.store(nativeBase,std::memory_order_release);
    return true;
}

extern "C" __declspec(dllexport) int __cdecl BAR_ReadEditorCamera(std::uintptr_t sceneView,float* output6) noexcept {
    if(!active.load(std::memory_order_acquire) || !editor_camera_bridge::WritableOutput(output6)) return 0;
    std::array<float,6> value{};
    if(!editor_camera_bridge::ReadCamera(sceneView,value)) return 0;
    // Reject output overlapping the scene fields/type we read. CLR supplies its own buffer.
    const auto output=reinterpret_cast<std::uintptr_t>(output6);
    constexpr auto bytes=sizeof(value);
    if(output<sceneView+editor_camera_bridge::CameraPositionOffset+sizeof(std::array<float,3>) &&
       output+bytes>sceneView) return 0;
    return editor_camera_bridge::CommitOutput(output6,value)?1:0;
}
