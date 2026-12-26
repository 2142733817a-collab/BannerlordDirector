#pragma once

// Optional process-scoped audio for BarWindowCapture. The only activation path
// is the virtual process loopback device, restricted to the validated game PID.
#include <windows.h>
#include <mmdeviceapi.h>
#include <audioclient.h>
#include <audioclientactivationparams.h>
#include <winrt/base.h>
#include <algorithm>
#include <array>
#include <atomic>
#include <chrono>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <memory>
#include <string>
#include <thread>
#include <vector>

#pragma comment(lib, "Mmdevapi.lib")

namespace bar_audio {
using Clock = std::chrono::steady_clock;
using Ticks = std::chrono::duration<int64_t, std::ratio<1, 10000000>>;
constexpr int64_t Rate = 48000;
constexpr DWORD Block = 4; // Two little-endian PCM16 samples per frame.

struct Failure { char const* reason; HRESULT code = E_FAIL; };
inline void Check(HRESULT hr, char const* reason) {
    if (FAILED(hr)) throw Failure{reason, hr};
}
inline void CheckWin(BOOL ok, char const* reason) {
    if (!ok) throw Failure{reason, HRESULT_FROM_WIN32(GetLastError())};
}
inline bool LocalFile(std::wstring const& path) {
    // Reject drive-relative paths, alternate streams and device/pipe names.
    return path.size() > 3 && ((path[0] >= L'A' && path[0] <= L'Z') ||
        (path[0] >= L'a' && path[0] <= L'z')) && path[1] == L':' &&
        (path[2] == L'\\' || path[2] == L'/') && path.find(L':', 2) == std::wstring::npos &&
        path.back() != L'\\' && path.back() != L'/';
}
inline WAVEFORMATEX Format() {
    return {WAVE_FORMAT_PCM, 2, static_cast<DWORD>(Rate), static_cast<DWORD>(Rate * Block),
            static_cast<WORD>(Block), 16, 0};
}
inline AUDIOCLIENT_ACTIVATION_PARAMS Parameters(DWORD pid) {
    AUDIOCLIENT_ACTIVATION_PARAMS params{};
    params.ActivationType = AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK;
    params.ProcessLoopbackParams.TargetProcessId = pid;
    params.ProcessLoopbackParams.ProcessLoopbackMode = PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE;
    return params;
}

// GetBuffer returns the QPC timestamp of the FIRST sample in 100 ns units.
// Calibrate against the exact BARC start without assuming a steady_clock epoch.
inline int64_t QpcEpoch(Clock::time_point start) {
    LARGE_INTEGER hz{}, counter{};
    CheckWin(QueryPerformanceFrequency(&hz), "qpc-frequency");
    CheckWin(QueryPerformanceCounter(&counter), "qpc-counter");
    auto elapsed = std::chrono::duration_cast<Ticks>(Clock::now() - start).count();
    return (counter.QuadPart / hz.QuadPart) * 10000000 +
           (counter.QuadPart % hz.QuadPart) * 10000000 / hz.QuadPart - elapsed;
}
inline int64_t Frames(int64_t ticks) {
    // 48000 / 10000000 == 3 / 625, rounded to the nearest audio frame.
    return (ticks * 3 + (ticks < 0 ? -312 : 312)) / 625;
}
inline int64_t Elapsed(Clock::time_point start) {
    return Frames(std::chrono::duration_cast<Ticks>(Clock::now() - start).count());
}
inline int64_t FirstSignal(BYTE const* data, size_t bytes) {
    if (!data) return -1;
    auto sample = std::find_if(data, data + bytes, [](BYTE b) { return b != 0; });
    return sample == data + bytes ? -1 : (sample - data) / Block;
}

struct Position { int64_t frame; bool estimated; };
inline Position Locate(UINT64 qpc, DWORD flags, int64_t epoch, int64_t now, int64_t count,
                       int64_t written, bool continuous) {
    // Bad device timestamps must not trigger unbounded silence, discard a new
    // packet as ancient, or move later packets backwards.
    if (qpc && qpc <= INT64_MAX && !(flags & AUDCLNT_BUFFERFLAGS_TIMESTAMP_ERROR)) {
        auto ticks = static_cast<int64_t>(qpc) - epoch;
        auto nowTicks = now * 625 / 3;
        if (ticks >= nowTicks - 10000000 && ticks <= nowTicks + 1000000)
            return {Frames(ticks), false};
    }
    auto arrival = now - count;
    if (continuous && arrival >= written - Rate / 10 && arrival <= written + Rate / 10)
        arrival = written;
    return {arrival, true};
}

struct Span { int64_t pad, skip, take; };
inline Span Place(int64_t written, int64_t position, int64_t count, int64_t limit,
                  bool continuous) {
    // Do not splice out samples in a continuous stream for sub-2 ms timestamp jitter.
    if (continuous && position >= written - 96 && position <= written + 96) position = written;
    auto pad = std::max<int64_t>(0, std::min(position, limit) - written);
    auto skip = std::clamp<int64_t>(written - position, 0, count);
    auto take = std::clamp<int64_t>(limit - written - pad, 0, count - skip);
    return {pad, skip, take};
}

// Windows retains this agile COM object until the activation callback has run.
// A stop or timeout may release the worker first. No callback touches Session.
struct Activation : winrt::implements<Activation, IActivateAudioInterfaceCompletionHandler> {
    winrt::handle done{CreateEventW(nullptr, TRUE, FALSE, nullptr)};
    AUDIOCLIENT_ACTIVATION_PARAMS params;
    PROPVARIANT blob{};
    HRESULT result = E_PENDING;
    winrt::com_ptr<::IUnknown> object;
    explicit Activation(DWORD pid) : params(Parameters(pid)) {
        if (!done) throw Failure{"activation-event"};
        blob.vt = VT_BLOB;
        blob.blob.cbSize = sizeof(params);
        blob.blob.pBlobData = reinterpret_cast<BYTE*>(&params);
    }
    HRESULT STDMETHODCALLTYPE ActivateCompleted(IActivateAudioInterfaceAsyncOperation* op) noexcept override {
        HRESULT hr = op->GetActivateResult(&result, object.put());
        if (FAILED(hr)) result = hr;
        SetEvent(done.get());
        return S_OK;
    }
};

// Schedule this new file for deletion before writing any bytes. Even a killed
// helper leaves no partial PCM. Only a joined, successful recording disarms it.
class Pcm {
    winrt::file_handle file_;
    void SetDiscard(bool discard) {
        FILE_DISPOSITION_INFO info{};
        info.DeleteFile = discard ? TRUE : FALSE;
        CheckWin(SetFileInformationByHandle(file_.get(), FileDispositionInfo, &info, sizeof(info)), "pcm-disposition");
    }
public:
    int64_t frames = 0;
    int64_t firstSignal = -1;
    void Open(std::wstring const& path) {
        file_.attach(CreateFileW(path.c_str(), GENERIC_WRITE | DELETE, 0, nullptr, CREATE_NEW,
                                FILE_ATTRIBUTE_NORMAL, nullptr));
        if (!file_) throw Failure{"pcm-create", HRESULT_FROM_WIN32(GetLastError())};
        if (GetFileType(file_.get()) != FILE_TYPE_DISK) throw Failure{"pcm-type"};
        SetDiscard(true);
    }
    void Append(BYTE const* data, int64_t count) {
        static constexpr std::array<BYTE, 16384> silence{};
        while (count > 0) {
            DWORD n = static_cast<DWORD>(std::min<int64_t>(count, silence.size() / Block));
            DWORD bytes = n * Block, done = 0;
            CheckWin(WriteFile(file_.get(), data ? data : silence.data(), bytes, &done, nullptr), "pcm-write");
            if (done != bytes) throw Failure{"pcm-short-write"};
            if (data) {
                if (firstSignal < 0) {
                    auto offset = FirstSignal(data, bytes);
                    if (offset >= 0) firstSignal = frames + offset;
                }
                data += bytes;
            }
            frames += n;
            count -= n;
        }
    }
    void Validate(int64_t limit) {
        if (firstSignal < 0 || firstSignal >= limit) throw Failure{"no-game-audio", S_FALSE};
        if (limit <= 0) throw Failure{"empty-recording"};
        // A packet already copied when stop arrived can straddle the cutoff.
        if (frames > limit) {
            LARGE_INTEGER end{};
            end.QuadPart = limit * Block;
            CheckWin(SetFilePointerEx(file_.get(), end, nullptr, FILE_BEGIN), "pcm-seek");
            CheckWin(SetEndOfFile(file_.get()), "pcm-truncate");
            frames = limit;
        } else Append(nullptr, limit - frames);
        CheckWin(FlushFileBuffers(file_.get()), "pcm-flush");
        LARGE_INTEGER size{};
        CheckWin(GetFileSizeEx(file_.get(), &size), "pcm-size");
        if (size.QuadPart != limit * Block) throw Failure{"pcm-length"};
    }
    void Publish() {
        SetDiscard(false);
        file_.close();
    }
    void Discard() noexcept { file_.close(); }
};

struct Run {
    DWORD pid = 0;
    std::wstring path;
    winrt::handle process, stop{CreateEventW(nullptr, TRUE, FALSE, nullptr)};
    Clock::time_point start{};
    std::atomic<int64_t> end{-1};
    Pcm pcm;
    uint64_t packets = 0, gaps = 0, estimated = 0;
    bool ready = false, success = false;

    winrt::com_ptr<IAudioClient> Activate() const {
        if (!pid || GetProcessId(process.get()) != pid ||
            WaitForSingleObject(process.get(), 0) != WAIT_TIMEOUT) throw Failure{"target-exited"};
        auto callback = winrt::make_self<Activation>(pid);
        winrt::com_ptr<IActivateAudioInterfaceAsyncOperation> operation;
        Check(ActivateAudioInterfaceAsync(VIRTUAL_AUDIO_DEVICE_PROCESS_LOOPBACK, __uuidof(IAudioClient),
              &callback->blob, callback.get(), operation.put()), "process-loopback");
        HANDLE events[] = {stop.get(), process.get(), callback->done.get()};
        DWORD result = WaitForMultipleObjects(3, events, FALSE, 3000);
        if (result == WAIT_TIMEOUT) throw Failure{"activation-timeout"};
        if (result != WAIT_OBJECT_0 + 2) throw Failure{"activation-interrupted"};
        Check(callback->result, "activation-result");
        if (!callback->object) throw Failure{"activation-empty"};
        return callback->object.as<IAudioClient>();
    }
    void Record() {
        if (!LocalFile(path)) throw Failure{"pcm-path"};
        auto epoch = QpcEpoch(start);
        winrt::handle samples{CreateEventW(nullptr, FALSE, FALSE, nullptr)};
        if (!samples) throw Failure{"sample-event"};
        auto audio = Activate();
        auto format = Format();
        Check(audio->Initialize(AUDCLNT_SHAREMODE_SHARED, AUDCLNT_STREAMFLAGS_LOOPBACK |
              AUDCLNT_STREAMFLAGS_EVENTCALLBACK | AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM,
              0, 0, &format, nullptr), "format");
        winrt::com_ptr<IAudioCaptureClient> source;
        Check(audio->GetService(__uuidof(IAudioCaptureClient), source.put_void()), "capture-service");
        Check(audio->SetEventHandle(samples.get()), "sample-callback");
        pcm.Open(path);
        std::vector<BYTE> copy(Rate * Block); // Upper bound of one second per packet.
        if (end >= 0 || WaitForSingleObject(process.get(), 0) != WAIT_TIMEOUT) throw Failure{"start-interrupted"};
        Check(audio->Start(), "start");
        struct Stream {
            IAudioClient* client;
            ~Stream() { if (client) client->Stop(); }
        } stream{audio.get()};
        ready = true;
        std::fprintf(stderr, "BARA ready pid=%lu rate=48000 channels=2 format=s16le\n", pid);
        HANDLE events[] = {stop.get(), process.get(), samples.get()};
        for (;;) {
            DWORD event = WaitForMultipleObjects(3, events, FALSE, 100);
            if (event == WAIT_FAILED) throw Failure{"sample-wait"};
            if (event == WAIT_OBJECT_0 + 1) throw Failure{"target-exited"};
            // Empty packets are normal while the game is silent. Poll as well
            // as waiting for events so a lost notification cannot block stop.
            for (;;) {
                BYTE* data = nullptr;
                UINT32 count = 0;
                DWORD flags = 0;
                UINT64 qpc = 0;
                HRESULT hr = source->GetBuffer(&data, &count, &flags, nullptr, &qpc);
                if (hr == AUDCLNT_S_BUFFER_EMPTY) break;
                Check(hr, "read-buffer");
                bool silent = (flags & AUDCLNT_BUFFERFLAGS_SILENT) != 0;
                bool valid = count > 0 && count <= Rate && (silent || data);
                if (valid && !silent) std::memcpy(copy.data(), data, count * Block);
                Check(source->ReleaseBuffer(count), "release-buffer");
                if (!valid) throw Failure{"invalid-packet"};
                auto now = Elapsed(start);
                auto limit = end.load();
                bool discontinuity = (flags & AUDCLNT_BUFFERFLAGS_DATA_DISCONTINUITY) != 0;
                if (discontinuity) ++gaps;
                bool continuous = packets != 0 && !discontinuity;
                auto position = Locate(qpc, flags, epoch, now, count, pcm.frames, continuous);
                if (position.estimated) ++estimated;
                auto span = Place(pcm.frames, position.frame, count, limit < 0 ? INT64_MAX : limit, continuous);
                pcm.Append(nullptr, span.pad);
                pcm.Append(silent ? nullptr : copy.data() + span.skip * Block, span.take);
                ++packets;
                if (limit >= 0 && pcm.frames >= limit) break;
            }
            if (end >= 0) break;
            // Bound trailing work when the process spends a long time silent.
            // Leave 250 ms for normal device and scheduler latency.
            auto overdue = Elapsed(start) - Rate / 4 - pcm.frames;
            if (overdue > 0) pcm.Append(nullptr, overdue);
        }
        HRESULT stopped = audio->Stop();
        stream.client = nullptr;
        Check(stopped, "stop");
        pcm.Validate(end.load());
    }
    void Work() noexcept {
        Failure error{"audio-worker"};
        try {
            winrt::init_apartment(winrt::apartment_type::multi_threaded);
            struct Apartment { ~Apartment() { winrt::uninit_apartment(); } } apartment;
            Record();
            success = true;
            return;
        } catch (Failure const& f) { error = f; }
          catch (winrt::hresult_error const& e) { error = {"audio-interface", e.code()}; }
          catch (...) {}
        pcm.Discard();
        std::fprintf(stderr, "BARA %s reason=%s hr=0x%08lX\n",
            ready && error.code != S_FALSE ? "failed" : "unavailable",
            error.reason, static_cast<unsigned long>(error.code));
    }
};

class Session {
    std::shared_ptr<Run> run_;
    std::thread worker_;
public:
    void Start(std::wstring const& path, HANDLE target, DWORD pid, Clock::time_point start) noexcept {
        try {
            auto run = std::make_shared<Run>();
            if (!run->stop || !DuplicateHandle(GetCurrentProcess(), target, GetCurrentProcess(),
                    run->process.put(), 0, FALSE, DUPLICATE_SAME_ACCESS)) throw Failure{"target-handle"};
            run->path = path; run->pid = pid; run->start = start;
            worker_ = std::thread([run] { run->Work(); });
            run_ = std::move(run);
        } catch (...) { std::fprintf(stderr, "BARA unavailable reason=worker-start\n"); }
    }
    void RequestStop() noexcept {
        if (!run_ || run_->end >= 0) return;
        run_->end = Elapsed(run_->start);
        SetEvent(run_->stop.get());
    }
    void Finish(bool videoOk) noexcept {
        if (!worker_.joinable()) return;
        RequestStop();
        auto worker = static_cast<HANDLE>(worker_.native_handle());
        if (WaitForSingleObject(worker, 700) != WAIT_OBJECT_0) {
            CancelSynchronousIo(worker);
            if (WaitForSingleObject(worker, 150) != WAIT_OBJECT_0) {
                // An unresponsive audio service must never fail the video or
                // touch a destroyed Capture. Only this thread can publish PCM.
                std::fprintf(stderr, "BARA failed reason=shutdown-timeout\n");
                worker_.detach();
                run_.reset();
                return;
            }
        }
        worker_.join();
        auto run = std::move(run_);
        if (!run->success) return;
        if (!videoOk) {
            std::fprintf(stderr, "BARA failed reason=no-video\n");
            return;
        }
        try {
            run->pcm.Publish();
            std::fprintf(stderr, "BARA complete frames=%lld bytes=%lld packets=%llu gaps=%llu estimated=%llu\n",
                run->pcm.frames, run->pcm.frames * Block, run->packets, run->gaps, run->estimated);
        } catch (...) { std::fprintf(stderr, "BARA failed reason=pcm-publish\n"); }
    }
    ~Session() { Finish(false); }
};

template<class Expect>
void SelfTest(Expect expect) {
    expect(LocalFile(L"E:\\导演 影片\\take.pcm") && LocalFile(L"C:/video/take.pcm"));
    expect(!LocalFile(L"take.pcm") && !LocalFile(L"D:take.pcm") && !LocalFile(L"\\take.pcm"));
    expect(!LocalFile(L"\\\\.\\pipe\\audio") && !LocalFile(L"C:\\take.mp4:audio"));
    auto params = Parameters(4321);
    expect(params.ActivationType == AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK &&
        params.ProcessLoopbackParams.TargetProcessId == 4321 &&
        params.ProcessLoopbackParams.ProcessLoopbackMode == PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE);
    auto wave = Format();
    expect(wave.wFormatTag == WAVE_FORMAT_PCM && wave.nChannels == 2 && wave.nSamplesPerSec == 48000 &&
        wave.wBitsPerSample == 16 && wave.nBlockAlign == 4 && wave.nAvgBytesPerSec == 192000);
    expect(Frames(10000000) == Rate && Frames(100000) == 480 && Frames(-100000) == -480);
    expect(Frames(86400LL * 10000000) == 4147200000LL);
    auto stamp = Locate(11250000, 0, 10000000, 6500, 480, 0, false);
    expect(!stamp.estimated && stamp.frame == 6000);
    auto late = Locate(11250000, 0, 10000000, 96000, 480, 0, false);
    expect(late.estimated && late.frame == 95520);
    auto bad = Locate(UINT64_MAX, AUDCLNT_BUFFERFLAGS_TIMESTAMP_ERROR, 10000000, 6990, 480, 6480, true);
    expect(bad.estimated && bad.frame == 6480);
    auto restart = Locate(0, 0, 10000000, 96000, 480, 6480, true);
    expect(restart.estimated && restart.frame == 95520);
    auto first = Place(0, Frames(1250000), 480, INT64_MAX, false);
    expect(first.pad == 6000 && first.skip == 0 && first.take == 480);
    auto jitter = Place(6480, 6470, 480, INT64_MAX, true);
    expect(jitter.pad == 0 && jitter.skip == 0 && jitter.take == 480);
    auto gap = Place(6960, 7920, 480, INT64_MAX, false);
    expect(gap.pad == 960 && gap.skip == 0 && gap.take == 480);
    auto overlap = Place(8400, 8160, 480, INT64_MAX, false);
    expect(overlap.pad == 0 && overlap.skip == 240 && overlap.take == 240);
    auto clipped = Place(8640, 8640, 480, 9000, true);
    expect(clipped.take == 360);
    auto beyond = Place(8640, 10000, 480, 9000, false);
    expect(beyond.pad == 360 && beyond.take == 0);
    auto early = Place(0, -240, 480, 480, false);
    expect(early.skip == 240 && early.take == 240);
    std::array<BYTE, 8> audio{};
    expect(FirstSignal(nullptr, 8) == -1 && FirstSignal(audio.data(), audio.size()) == -1);
    audio[7] = 0x80;
    expect(FirstSignal(audio.data(), audio.size()) == 1);
}
} // namespace bar_audio
