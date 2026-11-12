#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <Windows.h>
#include <algorithm>
#include <array>
#include <atomic>
#include <cmath>
#include <cstdint>
#include <cstring>
#include <iostream>
#include <limits>
#include <map>
#include <vector>

// Isolated synthetic reader. Never loads Native.dll, Qt, or a running game.
namespace bar {
std::atomic<bool> active{false};
std::uintptr_t nativeBase=0x710000000000;
std::map<std::uintptr_t,std::vector<std::uint8_t>> image;
std::vector<std::pair<std::uintptr_t,std::size_t>> reads;
std::uintptr_t scene{},failAddress{},mutateAddress{};
std::uintptr_t editorViewOwner{};
int mutation{},positionReads{};
bool ReadAt(std::uintptr_t address,void* output,std::size_t count) noexcept {
    reads.emplace_back(address,count);
    if(address==failAddress) return false;
    const auto found=image.find(address);
    if(found!=image.end()){
        if(count!=found->second.size()) return false;
        std::memcpy(output,found->second.data(),count);
        return true;
    }
    SIZE_T received{};
    if(!address || !count || address>UINTPTR_MAX-count ||
       !ReadProcessMemory(GetCurrentProcess(),reinterpret_cast<const void*>(address),output,count,&received) || received!=count) return false;
    if(address==scene+0x910 && ++positionReads==1 && mutation){
        if(mutation==1) *reinterpret_cast<float*>(mutateAddress)=22.0f;
        if(mutation==2) *reinterpret_cast<std::uintptr_t*>(scene)=nativeBase+1;
        if(mutation==3) editorViewOwner=0;
    }
    return true;
}
template<class T> bool ReadValue(std::uintptr_t address,T& value) noexcept { return ReadAt(address,&value,sizeof(value)); }
template<class T,std::size_t N> bool CheckBytes(std::uintptr_t rva,const std::array<T,N>& expected) noexcept {
    std::array<T,N> actual{};
    return ReadAt(nativeBase+rva,actual.data(),sizeof(actual)) && actual==expected;
}
#include "../../Source/Native/EditorCameraBridge.inl"
} // namespace bar

namespace {
unsigned checks{},failures{};
void Check(bool value,const char* name){
    ++checks;
    if(!value){ ++failures; std::cout<<"FAIL: "<<name<<'\n'; }
    else std::cout<<"PASS: "<<name<<'\n';
}
template<std::size_t N> void ImageBytes(std::uintptr_t rva,const std::array<std::uint8_t,N>& value){
    bar::image[bar::nativeBase+rva]={value.begin(),value.end()};
}
void ResetImage(){
    using namespace bar::editor_camera_bridge;
    bar::image.clear();
    ImageBytes(0x94C310,CameraGetFrameCode);
    ImageBytes(0x6B2788,CameraGetFrameRegistration);
    ImageBytes(0x6B711F,SceneViewSetCameraRegistration);
    ImageBytes(0x9C85A3,SceneViewCameraCopyCode);
    ImageBytes(0x64728B,SceneViewIdentityCode);
    ImageBytes(0xCFF9DE,EditorSceneViewGetterCode);
    ImageBytes(0xD0B710,EditorSceneViewRegistration);
    const auto pointer=bar::nativeBase+SceneViewDestructorRva;
    auto& data=bar::image[bar::nativeBase+SceneViewVtableRva];
    data.resize(sizeof(pointer)); std::memcpy(data.data(),&pointer,sizeof(pointer));
    const auto owner=reinterpret_cast<std::uintptr_t>(&bar::editorViewOwner);
    auto& global=bar::image[bar::nativeBase+EditorSceneViewHolderRva];
    global.resize(sizeof(owner)); std::memcpy(global.data(),&owner,sizeof(owner));
}
constexpr std::array<float,6> sentinel{{1234,1235,1236,1237,1238,1239}};
void ResetScene(){
    std::memset(reinterpret_cast<void*>(bar::scene),0,0x1000);
    *reinterpret_cast<std::uintptr_t*>(bar::scene)=bar::nativeBase+bar::editor_camera_bridge::SceneViewVtableRva;
    const std::array<float,4> position{{10,20,30,std::numeric_limits<float>::quiet_NaN()}};
    const std::array<float,4> up{{0,-0.6f,0.8f,std::numeric_limits<float>::infinity()}};
    std::memcpy(reinterpret_cast<void*>(bar::scene+0x910),position.data(),sizeof(position));
    std::memcpy(reinterpret_cast<void*>(bar::scene+0x900),up.data(),sizeof(up));
    bar::failAddress=0; bar::mutation=0; bar::positionReads=0; bar::reads.clear();
    bar::editorViewOwner=bar::scene;
    bar::active.store(true); bar::editor_camera_bridge::validatedNativeBase.store(bar::nativeBase);
}
void Rejected(std::uintptr_t pointer,const char* name){
    auto output=sentinel;
    Check(bar::BAR_ReadEditorCamera(pointer,output.data())==0 && output==sentinel,name);
}
}

int main(){
    using namespace bar::editor_camera_bridge;
    auto* object=VirtualAlloc(nullptr,0x1000,MEM_RESERVE|MEM_COMMIT,PAGE_READWRITE);
    if(!object) return 2;
    bar::scene=reinterpret_cast<std::uintptr_t>(object);
    ResetImage();
    Check(bar::ValidateEditorCameraBridge(),"exact synthetic loaded bytes and relocated SceneView vtable accepted");
    Check(!bar::active.load(),"validation alone never activates host");
    for(const auto rva:std::array<std::uintptr_t,7>{{0x94C310,0x6B2788,0x6B711F,0x9C85A3,0x64728B,0xCFF9DE,0xD0B710}}){
        ResetImage(); bar::image[bar::nativeBase+rva][0]^=1;
        Check(!bar::ValidateEditorCameraBridge() && validatedNativeBase.load()==0,"any loaded instruction/registration mismatch clears camera gate");
    }
    ResetImage(); bar::image[bar::nativeBase+SceneViewVtableRva][0]^=1;
    Check(!bar::ValidateEditorCameraBridge(),"relocated vtable target mismatch rejected");
    const auto correctBase=bar::nativeBase;
    bar::nativeBase=0;
    Check(!bar::ValidateEditorCameraBridge(),"null native base rejected");
    bar::nativeBase=UINTPTR_MAX-4;
    Check(!bar::ValidateEditorCameraBridge(),"overflow native base rejected before reads");
    bar::nativeBase=correctBase; ResetImage();
    Check(bar::ValidateEditorCameraBridge(),"exact byte gates revalidate after failure");

    ResetScene();
    auto output=sentinel;
    Check(bar::BAR_ReadEditorCamera(bar::scene,output.data())==1,"valid typed SceneView snapshot succeeds");
    Check(output[0]==10 && output[1]==20 && output[2]==30,"position uses copied Camera frame origin at View+910");
    Check(output[3]==0 && output[4]==0.6f && output[5]==-0.8f,"forward exactly negates rotation.u at View+900");
    Check(bar::reads.size()==10 && std::all_of(bar::reads.begin(),bar::reads.end(),[](const auto& read){
        return (read.first==bar::scene && read.second==8) ||
          ((read.first==bar::nativeBase+EditorSceneViewHolderRva || read.first==reinterpret_cast<std::uintptr_t>(&bar::editorViewOwner)) && read.second==8) ||
          ((read.first==bar::scene+0x900 || read.first==bar::scene+0x910) && read.second==12);
    }),"reader only samples editor owner/type and two XYZ triplets twice; ignores padding W");

    ResetScene(); bar::active.store(false); Rejected(bar::scene,"inactive host leaves output unchanged");
    Check(bar::reads.empty(),"inactive host never reads scene");
    ResetScene(); validatedNativeBase.store(0); Rejected(bar::scene,"unvalidated host leaves output unchanged");
    ResetScene(); validatedNativeBase.store(bar::nativeBase+1); Rejected(bar::scene,"gate from different native base rejected");
    ResetScene(); Rejected(0,"null SceneView rejected");
    Rejected(UINTPTR_MAX-4,"overflow SceneView rejected");
    Rejected(1,"unreadable SceneView rejected");
    ResetScene(); *reinterpret_cast<std::uintptr_t*>(bar::scene)=bar::nativeBase+0x13C6F20;
    Rejected(bar::scene,"wrong Native object vtable rejected");
    ResetScene(); *reinterpret_cast<std::uintptr_t*>(bar::scene)=0;
    Rejected(bar::scene,"null object vtable rejected");
    ResetScene(); bar::editorViewOwner=0; Rejected(bar::scene,"absent current editor view rejected");
    ResetScene(); bar::editorViewOwner=bar::scene+0x100; Rejected(bar::scene,"noneditor SceneView argument rejected even with matching type");
    ResetScene(); bar::failAddress=bar::nativeBase+EditorSceneViewHolderRva; Rejected(bar::scene,"unreadable editor global rejected");
    ResetScene(); bar::failAddress=reinterpret_cast<std::uintptr_t>(&bar::editorViewOwner); Rejected(bar::scene,"unreadable editor view holder rejected");
    for(const auto offset:std::array<std::uintptr_t,3>{{0,0x900,0x910}}){
        ResetScene(); bar::failAddress=bar::scene+offset; Rejected(bar::scene,"individual unreadable type/XYZ read rejected");
    }
    for(std::size_t index=0;index<6;++index){
        ResetScene();
        const auto offset=index<3?0x910:0x900;
        reinterpret_cast<float*>(bar::scene+offset)[index%3]=std::numeric_limits<float>::quiet_NaN();
        Rejected(bar::scene,"any XYZ NaN rejected");
        ResetScene();
        reinterpret_cast<float*>(bar::scene+offset)[index%3]=std::numeric_limits<float>::infinity();
        Rejected(bar::scene,"any XYZ infinity rejected");
    }
    ResetScene(); std::memset(reinterpret_cast<void*>(bar::scene+0x900),0,12);
    Rejected(bar::scene,"zero forward rejected");
    ResetScene(); bar::mutation=1; bar::mutateAddress=bar::scene+0x910;
    Rejected(bar::scene,"changing camera snapshot rejected without output");
    ResetScene(); bar::mutation=2;
    Rejected(bar::scene,"changing SceneView type/lifetime rejected without output");
    ResetScene(); bar::mutation=3;
    Rejected(bar::scene,"changing current editor view owner rejected without output");
    ResetScene();
    Check(bar::BAR_ReadEditorCamera(bar::scene,nullptr)==0,"null output rejected");
    Check(bar::BAR_ReadEditorCamera(bar::scene,reinterpret_cast<float*>(1))==0,"invalid output rejected without exception");
    auto* buffer=static_cast<std::uint8_t*>(VirtualAlloc(nullptr,0x2000,MEM_RESERVE|MEM_COMMIT,PAGE_READWRITE));
    if(!buffer) return 2;
    std::memcpy(buffer,sentinel.data(),sizeof(sentinel));
    Check(bar::BAR_ReadEditorCamera(bar::scene,reinterpret_cast<float*>(buffer+1))==0,"unaligned output rejected");
    Check(std::memcmp(buffer,sentinel.data(),sizeof(sentinel))==0,"unaligned output never mutated");
    DWORD old{};
    Check(VirtualProtect(buffer,0x1000,PAGE_READONLY,&old)!=FALSE,"synthetic output readonly protection set");
    Check(bar::BAR_ReadEditorCamera(bar::scene,reinterpret_cast<float*>(buffer))==0 &&
          std::memcmp(buffer,sentinel.data(),sizeof(sentinel))==0,"readonly output rejected and unchanged");
    Check(bar::BAR_ReadEditorCamera(bar::scene,reinterpret_cast<float*>(buffer+0x1000-12))==0,"cross-protection output rejected");
    Check(VirtualProtect(buffer,0x1000,PAGE_READWRITE,&old)!=FALSE,"synthetic output writable restored");
    Check(bar::BAR_ReadEditorCamera(bar::scene,reinterpret_cast<float*>(buffer))==1,"writable caller buffer receives snapshot");
    std::array<std::uint8_t,24> before{}; std::memcpy(before.data(),object,before.size());
    Check(bar::BAR_ReadEditorCamera(bar::scene,reinterpret_cast<float*>(object))==0 &&
          std::memcmp(before.data(),object,before.size())==0,"output overlapping game object rejected without mutation");
    VirtualFree(buffer,0,MEM_RELEASE); VirtualFree(object,0,MEM_RELEASE);
    std::cout<<"Camera bridge synthetic checks="<<checks<<" failures="<<failures<<'\n';
    return failures?1:0;
}
