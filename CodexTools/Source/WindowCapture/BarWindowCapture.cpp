// Final-window capture helper. BARC v2: LE header + timestamped top-down BGRA.
// A zero-payload packet is idle liveness, never a captured or duplicated frame.
// Never opens a display capture item, attaches to the game, or hooks its renderer.
#define NOMINMAX
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <dwmapi.h>
#include <d3d11.h>
#include <dxgi1_6.h>
#include <windows.graphics.capture.interop.h>
#include <windows.graphics.directx.direct3d11.interop.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Graphics.Capture.h>
#include <winrt/Windows.Graphics.DirectX.h>
#include <winrt/Windows.Graphics.DirectX.Direct3D11.h>
#include <algorithm>
#include <array>
#include <atomic>
#include <chrono>
#include <condition_variable>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <deque>
#include <limits>
#include <memory>
#include <mutex>
#include <stdexcept>
#include <string>
#include <thread>
#include <vector>
#include "BarGameHost.h"
#include "BarProcessAudio.h"

using namespace winrt;
using namespace winrt::Windows::Graphics::Capture;
using namespace winrt::Windows::Graphics::DirectX;
using namespace winrt::Windows::Graphics::DirectX::Direct3D11;
using Clock = std::chrono::steady_clock;

namespace {
struct Options {
    uint64_t hwnd = 0;
    DWORD pid = 0;
    int fps = 0;
    bool selfTest = false;
    std::wstring audioPcm;
};
struct Rect { int left, top, right, bottom; };
struct Crop { int left, top, width, height; };
struct Frame { int64_t timestamp = 0; std::vector<uint8_t> pixels; };
struct UniqueHandle {
    HANDLE value = nullptr;
    explicit UniqueHandle(HANDLE h = nullptr) : value(h) {}
    ~UniqueHandle() { if (value && value != INVALID_HANDLE_VALUE) CloseHandle(value); }
    UniqueHandle(UniqueHandle const&) = delete;
    UniqueHandle& operator=(UniqueHandle const&) = delete;
};
[[noreturn]] void Fail(char const* message) { throw std::runtime_error(message); }
uint64_t ParseNumber(std::wstring const& value) {
    if (value.empty()) Fail("missing unsigned decimal value");
    uint64_t n = 0;
    for (wchar_t c : value) {
        if (c < L'0' || c > L'9') Fail("arguments require unsigned decimal values");
        auto digit = static_cast<uint64_t>(c - L'0');
        if (n > (std::numeric_limits<uint64_t>::max() - digit) / 10) Fail("numeric argument overflow");
        n = n * 10 + digit;
    }
    return n;
}
Options Parse(std::vector<std::wstring> const& args) {
    Options o;
    if (args.size() == 1 && args[0] == L"--self-test") { o.selfTest = true; return o; }
    unsigned seen = 0;
    for (size_t i = 0; i < args.size(); i += 2) {
        if (i + 1 >= args.size()) Fail("expected --hwnd decimal --pid N --fps N");
        unsigned bit = 0;
        if (args[i] == L"--hwnd") bit = 1;
        else if (args[i] == L"--pid") bit = 2;
        else if (args[i] == L"--fps") bit = 4;
        else if (args[i] == L"--audio-pcm") bit = 8;
        else Fail("unknown argument");
        if ((seen & bit) != 0) Fail("duplicate argument");
        seen |= bit;
        if (bit == 8) {
            if (args[i + 1].empty()) Fail("missing --audio-pcm file path");
            o.audioPcm = args[i + 1];
            continue;
        }
        auto n = ParseNumber(args[i + 1]);
        if (bit == 1) o.hwnd = n;
        else if (bit == 2) {
            if (n > MAXDWORD) Fail("PID out of range");
            o.pid = static_cast<DWORD>(n);
        } else {
            if (n < 1 || n > 120) Fail("FPS must be 1..120");
            o.fps = static_cast<int>(n);
        }
    }
    if ((seen & 7) != 7 || o.hwnd == 0 || o.pid == 0) Fail("expected nonzero --hwnd decimal --pid N --fps N");
    if (o.hwnd > std::numeric_limits<uintptr_t>::max()) Fail("HWND out of range");
    return o;
}
int32_t PayloadBytes(int width, int height) {
    if (width < 2 || height < 2 || width > 16384 || height > 16384)
        Fail("unsupported client dimensions (each side must be 2..16384)");
    if (static_cast<int64_t>(width) * height > 33177600)
        Fail("client area exceeds 33177600 pixels");
    auto bytes = static_cast<int64_t>(width) * height * 4;
    if (bytes > std::numeric_limits<int32_t>::max()) Fail("frame exceeds protocol size");
    return static_cast<int32_t>(bytes);
}
Crop CalculateCrop(Rect frame, Rect client) {
    auto fw = static_cast<int64_t>(frame.right) - frame.left;
    auto fh = static_cast<int64_t>(frame.bottom) - frame.top;
    auto cw = static_cast<int64_t>(client.right) - client.left;
    auto ch = static_cast<int64_t>(client.bottom) - client.top;
    if (fw <= 0 || fh <= 0 || cw <= 0 || ch <= 0 ||
        client.left < frame.left || client.top < frame.top ||
        client.right > frame.right || client.bottom > frame.bottom) Fail("client area outside capture bounds");
    PayloadBytes(static_cast<int>(cw), static_cast<int>(ch));
    return {client.left - frame.left, client.top - frame.top, static_cast<int>(cw), static_cast<int>(ch)};
}
bool SameCrop(Crop a, Crop b) {
    return a.left == b.left && a.top == b.top && a.width == b.width && a.height == b.height;
}
void Put32(uint8_t* p, uint32_t n) {
    for (int i = 0; i < 4; ++i) p[i] = static_cast<uint8_t>(n >> (8 * i));
}
void Put64(uint8_t* p, uint64_t n) {
    for (int i = 0; i < 8; ++i) p[i] = static_cast<uint8_t>(n >> (8 * i));
}
std::array<uint8_t, 12> PacketHeader(size_t payload, int64_t timestamp, int64_t previous) {
    if (payload > static_cast<size_t>(std::numeric_limits<int32_t>::max())) Fail("packet payload overflow");
    if (timestamp < 0 || timestamp <= previous) Fail("capture packet timestamp did not advance");
    std::array<uint8_t, 12> header{};
    Put32(header.data(), static_cast<uint32_t>(payload));
    Put64(header.data() + 4, static_cast<uint64_t>(timestamp));
    return header;
}
bool IdleHeartbeatDue(int64_t now, int64_t lastUpdate, int64_t lastWrite, int64_t lastHeartbeat,
                      uint64_t pixelsWritten, size_t pendingGpu, size_t queued) {
    // Only genuinely unchanged content may keep a recording alive. GPU, writer,
    // and source-initialization stalls must remain visible to the receiver.
    return pixelsWritten > 0 && pendingGpu == 0 && queued == 0 &&
        now - lastUpdate >= 1000000 && now - lastWrite >= 1000000 &&
        now - lastHeartbeat >= 1000000;
}
void CopyRows(uint8_t* dst, uint8_t const* src, size_t rowBytes, size_t stride, size_t height) {
    if (stride < rowBytes) Fail("GPU row pitch smaller than client row");
    for (size_t y = 0; y < height; ++y) std::memcpy(dst + y * rowBytes, src + y * stride, rowBytes);
}
bool SampleDue(int64_t now, int64_t period, int64_t& deadline) {
    // A phase-locked deadline avoids halving capture rate when WGC callbacks jitter
    // just before 16.667/33.333 ms. Permit at most 1 ms of scheduling tolerance.
    if (now + 1000 < deadline) return false;
    deadline += period;
    if (deadline < now - period) deadline = now + period;
    return true;
}
std::string ErrorText(hresult_error const& e) { return to_string(e.message()); }
Rect AsRect(RECT r) { return {r.left, r.top, r.right, r.bottom}; }

struct Target {
    HWND window;
    DWORD pid;
    int frameWidth = 0, frameHeight = 0;
    Crop crop{};
    UniqueHandle process;
    explicit Target(Options o)
        : window(reinterpret_cast<HWND>(static_cast<uintptr_t>(o.hwnd))), pid(o.pid),
          process(OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION | SYNCHRONIZE, FALSE, o.pid)) {
        if (!process.value) Fail("cannot inspect requested game process");
        auto host = bar_host::Identify(bar_host::ProcessImage(process.value), pid, bar_host::HasLoadedModule);
        ValidateWindow();
        std::fprintf(stderr, "BARC host=%s pid=%lu\n",
            host == bar_host::Host::Launcher ? "launcher-engine" : "direct", pid);
    }
    void ValidateWindow() const {
        DWORD actual = 0;
        if (!IsWindow(window) || window == GetDesktopWindow() || window == GetShellWindow() ||
            GetAncestor(window, GA_ROOT) != window || !GetWindowThreadProcessId(window, &actual) ||
            actual != pid || pid == GetCurrentProcessId()) Fail("target HWND no longer belongs to requested game PID");
        if (WaitForSingleObject(process.value, 0) != WAIT_TIMEOUT) Fail("target game process exited");
        if (!IsWindowVisible(window)) Fail("target game window is hidden");
        if (IsIconic(window)) Fail("target game window is minimized");
        DWORD cloaked = 0;
        if (SUCCEEDED(DwmGetWindowAttribute(window, DWMWA_CLOAKED, &cloaked, sizeof(cloaked))) && cloaked)
            Fail("target game window is cloaked");
    }
    Crop Measure(int width, int height) const {
        ValidateWindow();
        RECT cr{}, wr{}, dr{};
        if (!GetClientRect(window, &cr) || !GetWindowRect(window, &wr)) Fail("cannot measure game client");
        POINT p{cr.left, cr.top}, q{cr.right, cr.bottom};
        if (!ClientToScreen(window, &p) || !ClientToScreen(window, &q)) Fail("cannot locate game client");
        Rect client{p.x, p.y, q.x, q.y};
        bool haveDwm = SUCCEEDED(DwmGetWindowAttribute(window, DWMWA_EXTENDED_FRAME_BOUNDS, &dr, sizeof(dr)));
        auto matches = [=](RECT const& r) { return r.right - r.left == width && r.bottom - r.top == height; };
        if (haveDwm && matches(dr)) return CalculateCrop(AsRect(dr), client);
        if (matches(wr)) return CalculateCrop(AsRect(wr), client);
        Fail("WGC size does not match measured window bounds; refusing an uncertain crop");
    }
    void CheckGeometry() const {
        if (!SameCrop(crop, Measure(frameWidth, frameHeight))) Fail("game client resized or DPI changed; restart recording");
    }
};

void RejectHdr(HWND window) {
    com_ptr<IDXGIFactory1> factory;
    check_hresult(CreateDXGIFactory1(__uuidof(IDXGIFactory1), factory.put_void()));
    auto monitor = MonitorFromWindow(window, MONITOR_DEFAULTTONEAREST);
    for (UINT ai = 0; ; ++ai) {
        com_ptr<IDXGIAdapter1> adapter;
        HRESULT hr = factory->EnumAdapters1(ai, adapter.put());
        if (hr == DXGI_ERROR_NOT_FOUND) break;
        check_hresult(hr);
        for (UINT oi = 0; ; ++oi) {
            com_ptr<IDXGIOutput> output;
            hr = adapter->EnumOutputs(oi, output.put());
            if (hr == DXGI_ERROR_NOT_FOUND) break;
            check_hresult(hr);
            DXGI_OUTPUT_DESC desc{};
            check_hresult(output->GetDesc(&desc));
            if (desc.Monitor != monitor) continue;
            auto output6 = output.try_as<IDXGIOutput6>();
            if (!output6) return; // Older SDR Windows/DXGI does not expose HDR descriptors.
            DXGI_OUTPUT_DESC1 desc1{};
            check_hresult(output6->GetDesc1(&desc1));
            if (desc1.ColorSpace != DXGI_COLOR_SPACE_RGB_FULL_G22_NONE_P709)
                Fail("HDR/advanced-color output is not supported by BGRA8 capture; use SDR before recording");
            return;
        }
    }
    Fail("cannot establish the target window display color space");
}

class Capture {
    Options options_;
    Target target_;
    bar_audio::Session audio_;
    std::shared_ptr<UniqueHandle> available_ = std::make_shared<UniqueHandle>(CreateEventW(nullptr, FALSE, FALSE, nullptr));
    std::atomic<bool> stop_{false}, failed_{false}, writerAbort_{false}, writerDone_{false}, inputDone_{false};
    std::atomic<uint64_t> received_{0}, sampled_{0}, gpuDrops_{0}, queueDrops_{0}, written_{0}, heartbeats_{0};
    std::atomic<int64_t> lastPacketWritten_{0};
    std::mutex queueMutex_, errorMutex_;
    std::condition_variable queueChanged_;
    std::deque<Frame> queue_;
    std::vector<Frame> reusable_; // At most four CPU buffers: queued, writing, or being filled.
    bool queueClosed_ = false;
    std::string error_;
    std::thread input_, writer_;
    com_ptr<ID3D11Device> device_;
    com_ptr<ID3D11DeviceContext> context_;
    IDirect3DDevice winrtDevice_{nullptr};
    GraphicsCaptureItem item_{nullptr};
    Direct3D11CaptureFramePool pool_{nullptr};
    GraphicsCaptureSession session_{nullptr};
    event_token arrived_{};
    bool arrivedRegistered_ = false;
    struct Slot { com_ptr<ID3D11Texture2D> texture; int64_t timestamp = 0; };
    std::array<Slot, 3> slots_;
    size_t read_ = 0, write_ = 0, pending_ = 0;
    Clock::time_point start_{};
    int64_t sampleDeadline_ = 0, lastTimestamp_ = -1, lastHeartbeatQueued_ = 0;
    bool cleaned_ = false;

    void SetFailure(std::string text) noexcept {
        { std::lock_guard<std::mutex> lock(errorMutex_); if (error_.empty()) error_ = std::move(text); }
        failed_ = true; stop_ = true;
        if (available_->value) SetEvent(available_->value);
        queueChanged_.notify_all();
    }
    bool Write(void const* source, size_t size) {
        auto p = static_cast<uint8_t const*>(source);
        HANDLE out = GetStdHandle(STD_OUTPUT_HANDLE);
        while (size && !writerAbort_) {
            DWORD chunk = static_cast<DWORD>(std::min<size_t>(size, 1024 * 1024)), done = 0;
            if (!WriteFile(out, p, chunk, &done, nullptr) || done == 0) return false;
            p += done; size -= done;
        }
        return size == 0;
    }
    void WriterLoop() noexcept {
        try {
            std::array<uint8_t, 16> header{};
            std::memcpy(header.data(), "BARC", 4);
            Put32(header.data() + 4, 2);
            Put32(header.data() + 8, static_cast<uint32_t>(target_.crop.width));
            Put32(header.data() + 12, static_cast<uint32_t>(target_.crop.height));
            if (!Write(header.data(), header.size())) Fail("cannot write capture protocol header");
            int64_t lastSent = -1;
            for (;;) {
                Frame frame;
                {
                    std::unique_lock<std::mutex> lock(queueMutex_);
                    queueChanged_.wait(lock, [&] { return queueClosed_ || !queue_.empty() || writerAbort_; });
                    if (writerAbort_ || (queueClosed_ && queue_.empty())) break;
                    frame = std::move(queue_.front()); queue_.pop_front();
                }
                auto fh = PacketHeader(frame.pixels.size(), frame.timestamp, lastSent);
                if (!Write(fh.data(), fh.size()) || !Write(frame.pixels.data(), frame.pixels.size()))
                    Fail("capture stdout closed or write cancelled");
                lastSent = frame.timestamp;
                lastPacketWritten_ = std::chrono::duration_cast<std::chrono::microseconds>(Clock::now() - start_).count();
                if (frame.pixels.empty()) ++heartbeats_;
                else {
                    ++written_;
                    std::lock_guard<std::mutex> lock(queueMutex_);
                    if (reusable_.size() < 4) reusable_.push_back(std::move(frame));
                }
            }
        } catch (std::exception const& e) { if (!writerAbort_) SetFailure(e.what()); }
        catch (...) { if (!writerAbort_) SetFailure("capture writer failed"); }
        writerDone_ = true;
    }
    void InputLoop() noexcept {
        std::string line;
        char ch;
        DWORD n = 0;
        HANDLE in = GetStdHandle(STD_INPUT_HANDLE);
        while (!stop_) {
            if (!ReadFile(in, &ch, 1, &n, nullptr) || n == 0) break;
            if (ch == '\n') {
                if (line == "stop" || line == "stop\r") break;
                SetFailure("unknown stdin command (expected stop)"); break;
            }
            if (line.size() >= 32) { SetFailure("stdin command too long"); break; }
            line += ch;
        }
        stop_ = true;
        SetEvent(available_->value);
        inputDone_ = true;
    }
    void Enqueue(Frame frame) {
        std::lock_guard<std::mutex> lock(queueMutex_);
        if (queueClosed_) return;
        // Keep the latest complete frames; backpressure never waits in the GPU loop.
        if (queue_.size() == 2) {
            if (!queue_.front().pixels.empty()) {
                ++queueDrops_;
                if (reusable_.size() < 4) reusable_.push_back(std::move(queue_.front()));
            }
            queue_.pop_front();
        }
        queue_.push_back(std::move(frame));
        queueChanged_.notify_one();
    }
    void DrainGpu() {
        while (pending_) {
            auto& s = slots_[read_];
            D3D11_MAPPED_SUBRESOURCE data{};
            HRESULT hr = context_->Map(s.texture.get(), 0, D3D11_MAP_READ, D3D11_MAP_FLAG_DO_NOT_WAIT, &data);
            if (hr == DXGI_ERROR_WAS_STILL_DRAWING) return;
            check_hresult(hr);
            Frame frame;
            try {
                { std::lock_guard<std::mutex> lock(queueMutex_);
                  if (!reusable_.empty()) { frame = std::move(reusable_.back()); reusable_.pop_back(); } }
                frame.timestamp = s.timestamp;
                frame.pixels.resize(static_cast<size_t>(PayloadBytes(target_.crop.width, target_.crop.height)));
                CopyRows(frame.pixels.data(), static_cast<uint8_t const*>(data.pData),
                         static_cast<size_t>(target_.crop.width) * 4, data.RowPitch,
                         static_cast<size_t>(target_.crop.height));
            } catch (...) { context_->Unmap(s.texture.get(), 0); throw; }
            context_->Unmap(s.texture.get(), 0);
            --pending_; read_ = (read_ + 1) % slots_.size();
            Enqueue(std::move(frame));
        }
    }
    void Receive() {
        Direct3D11CaptureFrame frame{nullptr};
        for (;;) {
            auto next = pool_.TryGetNextFrame();
            if (!next) break;
            ++received_;
            if (frame) frame.Close();
            frame = std::move(next);
        }
        if (!frame) return;
        auto now = Clock::now();
        auto elapsed = std::chrono::duration_cast<std::chrono::microseconds>(now - start_).count();
        if (!SampleDue(elapsed, 1000000 / options_.fps, sampleDeadline_)) { frame.Close(); return; }
        auto size = frame.ContentSize();
        if (size.Width != target_.frameWidth || size.Height != target_.frameHeight)
            Fail("captured window resized; restart recording");
        target_.CheckGeometry();
        if (pending_ == slots_.size()) { ++gpuDrops_; frame.Close(); return; }
        auto access = frame.Surface().as<::Windows::Graphics::DirectX::Direct3D11::IDirect3DDxgiInterfaceAccess>();
        com_ptr<ID3D11Texture2D> texture;
        check_hresult(access->GetInterface(__uuidof(ID3D11Texture2D), texture.put_void()));
        D3D11_TEXTURE2D_DESC desc{};
        texture->GetDesc(&desc);
        if (desc.Format != DXGI_FORMAT_B8G8R8A8_UNORM || desc.SampleDesc.Count != 1 ||
            desc.Width < static_cast<UINT>(target_.frameWidth) || desc.Height < static_cast<UINT>(target_.frameHeight))
            Fail("unexpected WGC texture format or dimensions");
        auto crop = target_.crop;
        D3D11_BOX box{static_cast<UINT>(crop.left), static_cast<UINT>(crop.top), 0,
                     static_cast<UINT>(crop.left + crop.width), static_cast<UINT>(crop.top + crop.height), 1};
        auto& slot = slots_[write_];
        slot.timestamp = std::max(lastTimestamp_ + 1, elapsed);
        lastTimestamp_ = slot.timestamp;
        context_->CopySubresourceRegion(slot.texture.get(), 0, 0, 0, 0, texture.get(), 0, &box);
        context_->Flush(); // Submit copy; subsequent Map is explicitly nonblocking.
        ++pending_; write_ = (write_ + 1) % slots_.size(); ++sampled_;
        frame.Close();
    }
    void Heartbeat(Clock::time_point now, Clock::time_point lastUpdate) {
        auto elapsed = std::chrono::duration_cast<std::chrono::microseconds>(now - start_).count();
        auto update = std::chrono::duration_cast<std::chrono::microseconds>(lastUpdate - start_).count();
        size_t queued;
        { std::lock_guard<std::mutex> lock(queueMutex_); queued = queue_.size(); }
        if (!IdleHeartbeatDue(elapsed, update, lastPacketWritten_, lastHeartbeatQueued_, written_, pending_, queued)) return;
        // DrainGpu ran first and no pending copy or queued pixel precedes us.
        // One stdout writer retains strict ordering against a frame being written.
        Frame frame;
        frame.timestamp = std::max(lastTimestamp_ + 1, elapsed);
        lastTimestamp_ = frame.timestamp; lastHeartbeatQueued_ = elapsed;
        Enqueue(std::move(frame));
    }
    void Cleanup() noexcept {
        if (cleaned_) return;
        cleaned_ = true;
        stop_ = true;
        audio_.RequestStop();
        try { if (arrivedRegistered_) pool_.FrameArrived(arrived_); } catch (...) {}
        try { if (session_) session_.Close(); } catch (...) {}
        try { if (pool_) pool_.Close(); } catch (...) {}
        if (input_.joinable()) {
            auto until = Clock::now() + std::chrono::seconds(1);
            while (!inputDone_ && Clock::now() < until) {
                CancelSynchronousIo(static_cast<HANDLE>(input_.native_handle())); Sleep(10);
            }
            if (!inputDone_) {
                std::fprintf(stderr, "BARC error: control pipe failed to stop\n");
                std::fflush(stderr); ExitProcess(3);
            }
            input_.join();
        }
        { std::lock_guard<std::mutex> lock(queueMutex_); queueClosed_ = true; }
        queueChanged_.notify_all();
        if (writer_.joinable()) {
            auto until = Clock::now() + std::chrono::milliseconds(1500);
            while (!writerDone_ && Clock::now() < until) Sleep(10);
            if (!writerDone_) {
                SetFailure("output consumer stalled during shutdown; final packet may be incomplete");
                writerAbort_ = true;
                queueChanged_.notify_all();
                // Repeated cancellation closes the small race between successive WriteFile calls.
                until = Clock::now() + std::chrono::milliseconds(500);
                while (!writerDone_ && Clock::now() < until) {
                    CancelSynchronousIo(static_cast<HANDLE>(writer_.native_handle())); Sleep(10);
                }
                if (!writerDone_) {
                    std::fprintf(stderr, "BARC error: output consumer blocked during shutdown\n");
                    std::fflush(stderr);
                    ExitProcess(3); // Only this helper process; never touches the game.
                }
            }
            writer_.join();
        }
        audio_.Finish(!failed_ && written_ > 0);
    }
public:
    explicit Capture(Options o) : options_(o), target_(o) {}
    ~Capture() { Cleanup(); }
    int Run() {
        try {
            if (!available_->value) Fail("cannot create capture signal");
            if (GetFileType(GetStdHandle(STD_OUTPUT_HANDLE)) != FILE_TYPE_PIPE ||
                GetFileType(GetStdHandle(STD_INPUT_HANDLE)) != FILE_TYPE_PIPE)
                Fail("capture requires redirected binary stdout and control stdin pipes");
            if (!GraphicsCaptureSession::IsSupported()) Fail("Windows Graphics Capture is unavailable");
            RejectHdr(target_.window);
            D3D_FEATURE_LEVEL level{};
            check_hresult(D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr,
                D3D11_CREATE_DEVICE_BGRA_SUPPORT, nullptr, 0, D3D11_SDK_VERSION,
                device_.put(), &level, context_.put()));
            auto dxgi = device_.as<IDXGIDevice>();
            com_ptr<::IInspectable> inspectable;
            check_hresult(CreateDirect3D11DeviceFromDXGIDevice(dxgi.get(), inspectable.put()));
            winrtDevice_ = inspectable.as<IDirect3DDevice>();
            auto factory = get_activation_factory<GraphicsCaptureItem, IGraphicsCaptureItemInterop>();
            check_hresult(factory->CreateForWindow(target_.window, guid_of<GraphicsCaptureItem>(), put_abi(item_)));
            auto size = item_.Size();
            target_.frameWidth = size.Width; target_.frameHeight = size.Height;
            target_.crop = target_.Measure(size.Width, size.Height);
            D3D11_TEXTURE2D_DESC desc{};
            desc.Width = static_cast<UINT>(target_.crop.width); desc.Height = static_cast<UINT>(target_.crop.height);
            desc.MipLevels = 1; desc.ArraySize = 1; desc.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
            desc.SampleDesc.Count = 1; desc.Usage = D3D11_USAGE_STAGING; desc.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
            for (auto& slot : slots_) check_hresult(device_->CreateTexture2D(&desc, nullptr, slot.texture.put()));
            pool_ = Direct3D11CaptureFramePool::CreateFreeThreaded(winrtDevice_,
                DirectXPixelFormat::B8G8R8A8UIntNormalized, 3, size);
            session_ = pool_.CreateCaptureSession(item_);
            session_.IsCursorCaptureEnabled(false);
            auto signal = available_;
            arrived_ = pool_.FrameArrived([signal](auto const&, auto const&) { SetEvent(signal->value); });
            arrivedRegistered_ = true;
            start_ = Clock::now();
            // Optional audio shares the BARC epoch and the already validated game
            // identity. Its activation, packet handling and disk I/O run separately.
            if (!options_.audioPcm.empty())
                audio_.Start(options_.audioPcm, target_.process.value, target_.pid, start_);
            writer_ = std::thread([this] { WriterLoop(); });
            input_ = std::thread([this] { InputLoop(); });
            std::fprintf(stderr, "BARC started hwnd=%llu pid=%lu client=%dx%d fps=%d format=BGRA8 SDR\n",
                static_cast<unsigned long long>(options_.hwnd), options_.pid,
                target_.crop.width, target_.crop.height, options_.fps);
            session_.StartCapture();
            auto lastFrame = start_, nextGeometry = start_, nextColorCheck = start_;
            uint64_t previousReceived = 0;
            while (!stop_) {
                WaitForSingleObject(available_->value, 4);
                if (stop_) break;
                auto now = Clock::now();
                if (now >= nextGeometry) {
                    target_.CheckGeometry(); nextGeometry = now + std::chrono::milliseconds(100);
                }
                if (now >= nextColorCheck) {
                    RejectHdr(target_.window); nextColorCheck = now + std::chrono::seconds(2);
                }
                DrainGpu(); Receive(); DrainGpu();
                if (received_.load() != previousReceived) { previousReceived = received_; lastFrame = now; }
                if (written_ == 0 && now - start_ > std::chrono::seconds(15))
                    Fail("WGC produced no initial pixel frame within fifteen seconds");
                Heartbeat(now, lastFrame);
            }
            audio_.RequestStop();
            // Finish pending GPU copies, with a bounded wait independent of stdout.
            auto deadline = Clock::now() + std::chrono::milliseconds(250);
            while (!failed_ && pending_ && Clock::now() < deadline) { DrainGpu(); Sleep(1); }
        } catch (hresult_error const& e) { SetFailure(ErrorText(e)); }
          catch (std::exception const& e) { SetFailure(e.what()); }
          catch (...) { SetFailure("unexpected window capture failure"); }
        Cleanup();
        std::fprintf(stderr, "BARC stats received=%llu sampled=%llu written=%llu idleHeartbeats=%llu gpuDrops=%llu queueDrops=%llu pendingDiscarded=%zu\n",
            static_cast<unsigned long long>(received_.load()), static_cast<unsigned long long>(sampled_.load()),
            static_cast<unsigned long long>(written_.load()), static_cast<unsigned long long>(heartbeats_.load()),
            static_cast<unsigned long long>(gpuDrops_.load()),
            static_cast<unsigned long long>(queueDrops_.load()), pending_);
        if (failed_) { std::fprintf(stderr, "BARC error: %s\n", error_.c_str()); return 2; }
        return 0;
    }
};

int SelfTest() {
    int count = 0;
    auto expect = [&](bool value) { ++count; if (!value) Fail("self-test assertion failed"); };
    auto rejects = [&](auto action) {
        bool rejected = false; try { action(); } catch (std::exception const&) { rejected = true; }
        expect(rejected);
    };
    // Test the actual game host policy without opening any window or device.
    using bar_host::Host;
    using bar_host::Identify;
    std::wstring bin = L"F:\\游戏库\\Mount & Blade II Bannerlord\\bin\\Win64_Shipping_Client\\";
    std::wstring launcher = L"TaleWorlds.MountAndBlade.Launcher.exe";
    std::wstring native = bin + L"TaleWorlds.Native.dll";
    unsigned queries = 0;
    auto loaded = [&](DWORD pid, std::wstring const& path) {
        ++queries;
        return pid == 34780 && bar_host::Equal(path, native);
    };
    expect(Identify(bin + L"Bannerlord.exe", 42, loaded) == Host::Direct);
    expect(Identify(bin + L"BANNERLORD.Native.EXE", 43, loaded) == Host::Direct);
    rejects([&] { Identify(bin + L"Other.exe", 34780, loaded); });
    rejects([&] { Identify(bin + launcher + L".bak", 34780, loaded); });
    rejects([&] { Identify(bin + L"Launcher.Native.exe", 34780, loaded); });
    rejects([&] { Identify(bin + launcher, 0, loaded); });
    rejects([&] { Identify(L"C:\\outside\\" + launcher, 34780, loaded); });
    rejects([&] { Identify(L"C:\\bin\\Win64_Shipping_wEditor\\" + launcher, 34780, loaded); });
    expect(queries == 0);
    expect(Identify(bin + launcher, 34780, loaded) == Host::Launcher);
    expect(Identify(bin + L"TALEWORLDS.MOUNTANDBLADE.LAUNCHER.EXE", 34780, loaded) == Host::Launcher);
    rejects([&] { Identify(bin + launcher, 34781, loaded); });
    rejects([&] { Identify(L"X:\\Other\\bin\\Win64_Shipping_Client\\" + launcher, 34780, loaded); });
    expect(queries == 4);
    auto self = bar_host::ProcessImage(GetCurrentProcess());
    expect(bar_host::HasLoadedModule(GetCurrentProcessId(), self));
    expect(!bar_host::HasLoadedModule(GetCurrentProcessId(), native));
    auto o = Parse({L"--hwnd", L"18446744073709551615", L"--pid", L"42", L"--fps", L"60"});
    expect(o.pid == 42 && o.fps == 60 && o.hwnd == UINT64_MAX && o.audioPcm.empty());
    auto withAudio = Parse({L"--audio-pcm", L"E:\\导演 影片\\take.pcm", L"--hwnd", L"1",
                            L"--pid", L"42", L"--fps", L"30"});
    expect(withAudio.pid == 42 && withAudio.audioPcm == L"E:\\导演 影片\\take.pcm");
    rejects([&] { Parse({L"--hwnd", L"1", L"--pid", L"42", L"--fps", L"30", L"--audio-pcm", L""}); });
    rejects([&] { Parse({L"--hwnd", L"1", L"--pid", L"42", L"--fps", L"30",
                         L"--audio-pcm", L"C:\\a.pcm", L"--audio-pcm", L"C:\\b.pcm"}); });
    rejects([&] { Parse({L"--hwnd", L"1", L"--fps", L"30", L"--audio-pcm", L"C:\\a.pcm"}); });
    bar_audio::SelfTest(expect);
    rejects([&] { Parse({L"--hwnd", L"-1", L"--pid", L"42", L"--fps", L"30"}); });
    rejects([&] { Parse({L"--hwnd", L"1", L"--pid", L"42", L"--fps", L"0"}); });
    rejects([&] { Parse({L"--hwnd", L"1", L"--pid", L"42", L"--fps", L"121"}); });
    rejects([&] { Parse({L"--hwnd", L"1", L"--pid", L"4294967296", L"--fps", L"30"}); });
    rejects([&] { Parse({L"--hwnd", L"1", L"--pid", L"42", L"--fps", L"30", L"--monitor", L"0"}); });
    rejects([&] { Parse({L"--hwnd", L"1", L"--pid", L"42", L"--fps", L"30", L"--pid", L"44"}); });
    rejects([&] { ParseNumber(L"18446744073709551616"); });
    rejects([&] { ParseNumber(L""); });
    expect(Parse({L"--self-test"}).selfTest);
    auto c = CalculateCrop({100, 100, 1380, 850}, {108, 130, 1372, 842});
    expect(c.left == 8 && c.top == 30 && c.width == 1264 && c.height == 712);
    auto negative = CalculateCrop({-1920, -50, 0, 1030}, {-1912, -20, -8, 1022});
    expect(negative.left == 8 && negative.top == 30 && negative.width == 1904);
    expect(SameCrop(CalculateCrop({0, 0, 1920, 1080}, {0, 0, 1920, 1080}), {0, 0, 1920, 1080}));
    rejects([&] { CalculateCrop({0, 0, 100, 100}, {-1, 0, 90, 90}); });
    rejects([&] { CalculateCrop({0, 0, 100, 100}, {0, 0, 101, 90}); });
    rejects([&] { PayloadBytes(0, 100); });
    rejects([&] { PayloadBytes(16385, 100); });
    rejects([&] { PayloadBytes(1, 1080); });
    rejects([&] { PayloadBytes(8192, 8192); });
    expect(PayloadBytes(7680, 4320) == 132710400);
    expect(PayloadBytes(1920, 1080) == 8294400);
    std::array<uint8_t, 12> bytes{};
    Put32(bytes.data(), 0x12345678); Put64(bytes.data() + 4, 0x0123456789abcdefULL);
    expect(bytes[0] == 0x78 && bytes[3] == 0x12 && bytes[4] == 0xef && bytes[11] == 0x01);
    auto heartbeatHeader = PacketHeader(0, 123, 122);
    expect(heartbeatHeader[0] == 0 && heartbeatHeader[3] == 0 && heartbeatHeader[4] == 123);
    rejects([&] { PacketHeader(0, -1, -2); });
    rejects([&] { PacketHeader(4, 12, 12); });
    rejects([&] { PacketHeader(static_cast<size_t>(INT32_MAX) + 1, 13, 12); });
    expect(IdleHeartbeatDue(3000000, 1000000, 1000000, 1000000, 1, 0, 0));
    expect(!IdleHeartbeatDue(3000000, 1000000, 1000000, 1000000, 1, 1, 0));
    expect(!IdleHeartbeatDue(3000000, 1000000, 1000000, 1000000, 1, 0, 1));
    expect(!IdleHeartbeatDue(3000000, 1000000, 1000000, 1000000, 0, 0, 0));
    expect(!IdleHeartbeatDue(3000000, 2500000, 1000000, 1000000, 1, 0, 0));
    expect(!IdleHeartbeatDue(3000000, 1000000, 2500000, 1000000, 1, 0, 0));
    expect(!IdleHeartbeatDue(3000000, 1000000, 1000000, 2500000, 1, 0, 0));
    int64_t previousPacket = -1;
    int realFrames = 0, idlePackets = 0;
    for (auto const& packet : std::array<std::pair<size_t, int64_t>, 4>{{{16, 0}, {0, 1000000}, {0, 2000000}, {16, 2000001}}}) {
        PacketHeader(packet.first, packet.second, previousPacket);
        previousPacket = packet.second;
        if (packet.first == 0) ++idlePackets; else ++realFrames;
    }
    expect(realFrames == 2 && idlePackets == 2 && previousPacket == 2000001);
    std::array<uint8_t, 12> padded{1,2,3,4,99,99,5,6,7,8,99,99};
    std::array<uint8_t, 8> packed{};
    CopyRows(packed.data(), padded.data(), 4, 6, 2);
    expect(packed[0] == 1 && packed[3] == 4 && packed[4] == 5 && packed[7] == 8);
    rejects([&] { CopyRows(packed.data(), padded.data(), 4, 3, 2); });
    int64_t deadline = 0;
    int samples = 0;
    for (int i = 0; i < 120; ++i) {
        auto jittered = static_cast<int64_t>(i) * 16667 + (i % 2 ? -400 : 400);
        if (SampleDue(jittered, 16666, deadline)) ++samples;
    }
    expect(samples >= 118); // A now+period scheduler commonly drops every other frame here.
    deadline = 0; samples = 0;
    for (int i = 0; i < 120; ++i) if (SampleDue(static_cast<int64_t>(i) * 16667, 33333, deadline)) ++samples;
    expect(samples >= 59 && samples <= 61);
    std::fprintf(stdout, "BARC self-test: %d checks passed; no windows or capture APIs accessed\n", count);
    return 0;
}
} // namespace

int wmain(int argc, wchar_t** argv) {
    try {
        std::vector<std::wstring> args;
        for (int i = 1; i < argc; ++i) args.emplace_back(argv[i]);
        auto o = Parse(args);
        if (o.selfTest) return SelfTest();
        // All measurements must be physical pixels, including mixed-DPI displays.
        if (!SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2))
            Fail("cannot establish per-monitor DPI awareness");
        init_apartment(apartment_type::multi_threaded);
        Capture capture(o);
        return capture.Run();
    } catch (hresult_error const& e) {
        std::fprintf(stderr, "BARC error: %s\n", ErrorText(e).c_str());
    } catch (std::exception const& e) {
        std::fprintf(stderr, "BARC error: %s\n", e.what());
    } catch (...) { std::fprintf(stderr, "BARC error: initialization failed\n"); }
    return 2;
}
