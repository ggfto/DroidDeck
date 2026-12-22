// Media Foundation Virtual Camera Source DLL ("DroidDeck Camera" - Windows 11 22H2+)
// Target: Windows 11 x64, MSVC C++17 (carregada pelo Windows FrameServer via MFCreateVirtualCamera)
// Lê quadros BGRA32 de %ProgramData%\DroidDeck\Camera\frame.shm e entrega NV12 @ 30fps.

#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <objbase.h>
#include <mfapi.h>
#include <mfidl.h>
#include <mfobjects.h>
#include <mferror.h>
#include <ks.h>
#include <ksproxy.h>
#include <ksmedia.h>

#include <atomic>
#include <cstring>
#include <string>

#include "../common/droiddeck_shm.h"

// {D4D0EC10-7A1B-4C8F-9E2A-31B5C7F9A002}
static const CLSID CLSID_DroidDeckMfCam =
    {0xd4d0ec10, 0x7a1b, 0x4c8f, {0x9e, 0x2a, 0x31, 0xb5, 0xc7, 0xf9, 0xa0, 0x02}};

// GUID de FrameServer (definido localmente para compilar mesmo em Windows SDK 10.0.19041)
static const GUID DD_MF_DEVICESTREAM_FRAMESERVER_SHARED =
    {0x1CB378E9, 0xB279, 0x41D4, {0xAF, 0x97, 0x34, 0xA2, 0x43, 0xE6, 0x83, 0x20}};

static constexpr wchar_t kFriendlyName[] = L"DroidDeck Camera";
static constexpr LONGLONG kFrameDuration = 333333; // ~30 fps (100ns units)
static constexpr uint32_t kFrameSourceTypeColor = 0x0001;

struct MfFormat {
    UINT32 width;
    UINT32 height;
};

static constexpr MfFormat kFormats[] = {
    {1280, 720},
    {640, 480},
};
static constexpr DWORD kFormatCount = sizeof(kFormats) / sizeof(kFormats[0]);

static HMODULE g_hModule = nullptr;
static std::atomic<long> g_dllRefCount{0};

static HRESULT CreateNv12MediaType(UINT32 width, UINT32 height, IMFMediaType** ppType) {
    if (!ppType) return E_POINTER;
    IMFMediaType* type = nullptr;
    HRESULT hr = MFCreateMediaType(&type);
    if (FAILED(hr)) return hr;

    hr = type->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video);
    if (SUCCEEDED(hr)) hr = type->SetGUID(MF_MT_SUBTYPE, MFVideoFormat_NV12);
    if (SUCCEEDED(hr)) hr = type->SetUINT32(MF_MT_INTERLACE_MODE, MFVideoInterlace_Progressive);
    if (SUCCEEDED(hr)) hr = type->SetUINT32(MF_MT_ALL_SAMPLES_INDEPENDENT, TRUE);
    if (SUCCEEDED(hr)) hr = MFSetAttributeSize(type, MF_MT_FRAME_SIZE, width, height);
    if (SUCCEEDED(hr)) hr = MFSetAttributeRatio(type, MF_MT_FRAME_RATE, 30, 1);
    if (SUCCEEDED(hr)) hr = MFSetAttributeRatio(type, MF_MT_PIXEL_ASPECT_RATIO, 1, 1);
    if (SUCCEEDED(hr)) hr = type->SetUINT32(MF_MT_DEFAULT_STRIDE, width);
    if (SUCCEEDED(hr)) hr = type->SetUINT32(MF_MT_FIXED_SIZE_SAMPLES, TRUE);
    if (SUCCEEDED(hr)) hr = type->SetUINT32(MF_MT_SAMPLE_SIZE, width * height * 3 / 2);

    if (SUCCEEDED(hr)) {
        *ppType = type;
    } else {
        type->Release();
    }
    return hr;
}

class DroidDeckMfSource;

// ---- IMFMediaStream2 + IKsControl ----
class DroidDeckMfStream final : public IMFMediaStream2, public IKsControl {
public:
    DroidDeckMfStream(DroidDeckMfSource* source, IMFStreamDescriptor* sd);
    ~DroidDeckMfStream();

    HRESULT Init();
    HRESULT Start(const PROPVARIANT* varStart);
    HRESULT Stop();
    HRESULT Shutdown();

    // IUnknown
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** ppv) override;
    ULONG STDMETHODCALLTYPE AddRef() override { return ++ref_; }
    ULONG STDMETHODCALLTYPE Release() override {
        ULONG r = --ref_;
        if (r == 0) delete this;
        return r;
    }

    // IMFMediaEventGenerator
    HRESULT STDMETHODCALLTYPE GetEvent(DWORD dwFlags, IMFMediaEvent** ppEvent) override {
        EnterCriticalSection(&cs_);
        HRESULT hr = shutdown_ ? MF_E_SHUTDOWN : S_OK;
        IMFMediaEventQueue* q = queue_;
        if (SUCCEEDED(hr) && q) q->AddRef();
        LeaveCriticalSection(&cs_);
        if (FAILED(hr) || !q) return MF_E_SHUTDOWN;
        hr = q->GetEvent(dwFlags, ppEvent);
        q->Release();
        return hr;
    }
    HRESULT STDMETHODCALLTYPE BeginGetEvent(IMFAsyncCallback* pCallback, IUnknown* punkState) override {
        EnterCriticalSection(&cs_);
        HRESULT hr = shutdown_ ? MF_E_SHUTDOWN : queue_->BeginGetEvent(pCallback, punkState);
        LeaveCriticalSection(&cs_);
        return hr;
    }
    HRESULT STDMETHODCALLTYPE EndGetEvent(IMFAsyncResult* pResult, IMFMediaEvent** ppEvent) override {
        EnterCriticalSection(&cs_);
        HRESULT hr = shutdown_ ? MF_E_SHUTDOWN : queue_->EndGetEvent(pResult, ppEvent);
        LeaveCriticalSection(&cs_);
        return hr;
    }
    HRESULT STDMETHODCALLTYPE QueueEvent(MediaEventType met, REFGUID guidExtendedType, HRESULT hrStatus, const PROPVARIANT* pvValue) override {
        EnterCriticalSection(&cs_);
        HRESULT hr = shutdown_ ? MF_E_SHUTDOWN : queue_->QueueEventParamVar(met, guidExtendedType, hrStatus, pvValue);
        LeaveCriticalSection(&cs_);
        return hr;
    }

    // IMFMediaStream
    HRESULT STDMETHODCALLTYPE GetMediaSource(IMFMediaSource** ppMediaSource) override;
    HRESULT STDMETHODCALLTYPE GetStreamDescriptor(IMFStreamDescriptor** ppStreamDescriptor) override {
        if (!ppStreamDescriptor) return E_POINTER;
        EnterCriticalSection(&cs_);
        if (shutdown_) { LeaveCriticalSection(&cs_); return MF_E_SHUTDOWN; }
        *ppStreamDescriptor = sd_;
        sd_->AddRef();
        LeaveCriticalSection(&cs_);
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE RequestSample(IUnknown* pToken) override;

    // IMFMediaStream2
    HRESULT STDMETHODCALLTYPE SetStreamState(MF_STREAM_STATE value) override {
        EnterCriticalSection(&cs_);
        if (shutdown_) { LeaveCriticalSection(&cs_); return MF_E_SHUTDOWN; }
        state_ = value;
        LeaveCriticalSection(&cs_);
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE GetStreamState(MF_STREAM_STATE* value) override {
        if (!value) return E_POINTER;
        EnterCriticalSection(&cs_);
        if (shutdown_) { LeaveCriticalSection(&cs_); return MF_E_SHUTDOWN; }
        *value = state_;
        LeaveCriticalSection(&cs_);
        return S_OK;
    }

    // IKsControl
    HRESULT STDMETHODCALLTYPE KsProperty(PKSPROPERTY, ULONG, LPVOID, ULONG, ULONG* BytesReturned) override {
        if (BytesReturned) *BytesReturned = 0;
        return HRESULT_FROM_WIN32(ERROR_SET_NOT_FOUND);
    }
    HRESULT STDMETHODCALLTYPE KsMethod(PKSMETHOD, ULONG, LPVOID, ULONG, ULONG* BytesReturned) override {
        if (BytesReturned) *BytesReturned = 0;
        return HRESULT_FROM_WIN32(ERROR_SET_NOT_FOUND);
    }
    HRESULT STDMETHODCALLTYPE KsEvent(PKSEVENT, ULONG, LPVOID, ULONG, ULONG* BytesReturned) override {
        if (BytesReturned) *BytesReturned = 0;
        return HRESULT_FROM_WIN32(ERROR_SET_NOT_FOUND);
    }

    IMFAttributes* StreamAttributes() const { return attrs_; }

private:
    std::atomic<ULONG> ref_{1};
    CRITICAL_SECTION cs_;
    DroidDeckMfSource* source_;
    IMFStreamDescriptor* sd_;
    IMFMediaEventQueue* queue_ = nullptr;
    IMFAttributes* attrs_ = nullptr;
    MF_STREAM_STATE state_ = MF_STREAM_STATE_STOPPED;
    bool shutdown_ = false;
    UINT32 width_ = kFormats[0].width;
    UINT32 height_ = kFormats[0].height;
    LONGLONG nextSampleTime_ = 0;
    LONGLONG nextPaceTime_ = 0;
    HANDLE paceTimer_ = nullptr;
    droiddeck::ShmReader shm_;
};

// ---- IMFMediaSourceEx + IMFGetService + IKsControl ----
class DroidDeckMfSource final : public IMFMediaSourceEx, public IMFGetService, public IKsControl {
public:
    DroidDeckMfSource();
    ~DroidDeckMfSource();

    HRESULT Init();

    // IUnknown
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** ppv) override {
        if (!ppv) return E_POINTER;
        if (riid == IID_IUnknown || riid == IID_IMFMediaEventGenerator ||
            riid == IID_IMFMediaSource || riid == IID_IMFMediaSourceEx) {
            *ppv = static_cast<IMFMediaSourceEx*>(this);
            AddRef();
            return S_OK;
        }
        if (riid == IID_IMFGetService) {
            *ppv = static_cast<IMFGetService*>(this);
            AddRef();
            return S_OK;
        }
        if (riid == __uuidof(IKsControl)) {
            *ppv = static_cast<IKsControl*>(this);
            AddRef();
            return S_OK;
        }
        *ppv = nullptr;
        return E_NOINTERFACE;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return ++ref_; }
    ULONG STDMETHODCALLTYPE Release() override {
        ULONG r = --ref_;
        if (r == 0) delete this;
        return r;
    }

    // IMFMediaEventGenerator
    HRESULT STDMETHODCALLTYPE GetEvent(DWORD dwFlags, IMFMediaEvent** ppEvent) override {
        EnterCriticalSection(&cs_);
        HRESULT hr = shutdown_ ? MF_E_SHUTDOWN : S_OK;
        IMFMediaEventQueue* q = queue_;
        if (SUCCEEDED(hr) && q) q->AddRef();
        LeaveCriticalSection(&cs_);
        if (FAILED(hr) || !q) return MF_E_SHUTDOWN;
        hr = q->GetEvent(dwFlags, ppEvent);
        q->Release();
        return hr;
    }
    HRESULT STDMETHODCALLTYPE BeginGetEvent(IMFAsyncCallback* pCallback, IUnknown* punkState) override {
        EnterCriticalSection(&cs_);
        HRESULT hr = shutdown_ ? MF_E_SHUTDOWN : queue_->BeginGetEvent(pCallback, punkState);
        LeaveCriticalSection(&cs_);
        return hr;
    }
    HRESULT STDMETHODCALLTYPE EndGetEvent(IMFAsyncResult* pResult, IMFMediaEvent** ppEvent) override {
        EnterCriticalSection(&cs_);
        HRESULT hr = shutdown_ ? MF_E_SHUTDOWN : queue_->EndGetEvent(pResult, ppEvent);
        LeaveCriticalSection(&cs_);
        return hr;
    }
    HRESULT STDMETHODCALLTYPE QueueEvent(MediaEventType met, REFGUID guidExtendedType, HRESULT hrStatus, const PROPVARIANT* pvValue) override {
        EnterCriticalSection(&cs_);
        HRESULT hr = shutdown_ ? MF_E_SHUTDOWN : queue_->QueueEventParamVar(met, guidExtendedType, hrStatus, pvValue);
        LeaveCriticalSection(&cs_);
        return hr;
    }

    // IMFMediaSource
    HRESULT STDMETHODCALLTYPE GetCharacteristics(DWORD* pdwCharacteristics) override {
        if (!pdwCharacteristics) return E_POINTER;
        EnterCriticalSection(&cs_);
        if (shutdown_) { LeaveCriticalSection(&cs_); return MF_E_SHUTDOWN; }
        *pdwCharacteristics = MFMEDIASOURCE_IS_LIVE;
        LeaveCriticalSection(&cs_);
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE CreatePresentationDescriptor(IMFPresentationDescriptor** ppPD) override {
        if (!ppPD) return E_POINTER;
        EnterCriticalSection(&cs_);
        if (shutdown_) { LeaveCriticalSection(&cs_); return MF_E_SHUTDOWN; }
        HRESULT hr = pd_->Clone(ppPD);
        LeaveCriticalSection(&cs_);
        return hr;
    }
    HRESULT STDMETHODCALLTYPE Start(IMFPresentationDescriptor* pPD, const GUID* pguidTimeFormat, const PROPVARIANT* pvarStartPosition) override;
    HRESULT STDMETHODCALLTYPE Stop() override;
    HRESULT STDMETHODCALLTYPE Pause() override { return MF_E_INVALID_STATE_TRANSITION; }
    HRESULT STDMETHODCALLTYPE Shutdown() override;

    // IMFMediaSourceEx
    HRESULT STDMETHODCALLTYPE GetSourceAttributes(IMFAttributes** ppAttributes) override {
        if (!ppAttributes) return E_POINTER;
        EnterCriticalSection(&cs_);
        if (shutdown_) { LeaveCriticalSection(&cs_); return MF_E_SHUTDOWN; }
        *ppAttributes = sourceAttrs_;
        sourceAttrs_->AddRef();
        LeaveCriticalSection(&cs_);
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE GetStreamAttributes(DWORD dwStreamIdentifier, IMFAttributes** ppAttributes) override {
        if (!ppAttributes) return E_POINTER;
        if (dwStreamIdentifier != 0) return MF_E_INVALIDSTREAMNUMBER;
        EnterCriticalSection(&cs_);
        if (shutdown_ || !stream_) { LeaveCriticalSection(&cs_); return MF_E_SHUTDOWN; }
        *ppAttributes = stream_->StreamAttributes();
        (*ppAttributes)->AddRef();
        LeaveCriticalSection(&cs_);
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE SetD3DManager(IUnknown*) override { return E_NOTIMPL; }

    // IMFGetService
    HRESULT STDMETHODCALLTYPE GetService(REFGUID, REFIID, LPVOID* ppvObject) override {
        if (ppvObject) *ppvObject = nullptr;
        return MF_E_UNSUPPORTED_SERVICE;
    }

    // IKsControl
    HRESULT STDMETHODCALLTYPE KsProperty(PKSPROPERTY, ULONG, LPVOID, ULONG, ULONG* BytesReturned) override {
        if (BytesReturned) *BytesReturned = 0;
        return HRESULT_FROM_WIN32(ERROR_SET_NOT_FOUND);
    }
    HRESULT STDMETHODCALLTYPE KsMethod(PKSMETHOD, ULONG, LPVOID, ULONG, ULONG* BytesReturned) override {
        if (BytesReturned) *BytesReturned = 0;
        return HRESULT_FROM_WIN32(ERROR_SET_NOT_FOUND);
    }
    HRESULT STDMETHODCALLTYPE KsEvent(PKSEVENT, ULONG, LPVOID, ULONG, ULONG* BytesReturned) override {
        if (BytesReturned) *BytesReturned = 0;
        return HRESULT_FROM_WIN32(ERROR_SET_NOT_FOUND);
    }

private:
    std::atomic<ULONG> ref_{1};
    CRITICAL_SECTION cs_;
    IMFMediaEventQueue* queue_ = nullptr;
    IMFAttributes* sourceAttrs_ = nullptr;
    IMFPresentationDescriptor* pd_ = nullptr;
    DroidDeckMfStream* stream_ = nullptr;
    bool shutdown_ = false;
    bool streamReported_ = false;
};

// ---- DroidDeckMfStream impl ----

DroidDeckMfStream::DroidDeckMfStream(DroidDeckMfSource* source, IMFStreamDescriptor* sd)
    : source_(source), sd_(sd) {
    ++g_dllRefCount;
    InitializeCriticalSection(&cs_);
    source_->AddRef();
    sd_->AddRef();
}

DroidDeckMfStream::~DroidDeckMfStream() {
    if (paceTimer_) CloseHandle(paceTimer_);
    if (queue_) queue_->Release();
    if (attrs_) attrs_->Release();
    if (sd_) sd_->Release();
    if (source_) source_->Release();
    DeleteCriticalSection(&cs_);
    --g_dllRefCount;
}

HRESULT DroidDeckMfStream::Init() {
    HRESULT hr = MFCreateEventQueue(&queue_);
    if (FAILED(hr)) return hr;
    hr = MFCreateAttributes(&attrs_, 4);
    if (FAILED(hr)) return hr;
    attrs_->SetGUID(MF_DEVICESTREAM_STREAM_CATEGORY, PINNAME_VIDEO_CAPTURE);
    attrs_->SetUINT32(MF_DEVICESTREAM_STREAM_ID, 0);
    attrs_->SetUINT32(DD_MF_DEVICESTREAM_FRAMESERVER_SHARED, 1);
    attrs_->SetUINT32(MF_DEVICESTREAM_ATTRIBUTE_FRAMESOURCE_TYPES, kFrameSourceTypeColor);
    return S_OK;
}

HRESULT STDMETHODCALLTYPE DroidDeckMfStream::QueryInterface(REFIID riid, void** ppv) {
    if (!ppv) return E_POINTER;
    if (riid == IID_IUnknown || riid == IID_IMFMediaEventGenerator ||
        riid == IID_IMFMediaStream || riid == IID_IMFMediaStream2) {
        *ppv = static_cast<IMFMediaStream2*>(this);
        AddRef();
        return S_OK;
    }
    if (riid == __uuidof(IKsControl)) {
        *ppv = static_cast<IKsControl*>(this);
        AddRef();
        return S_OK;
    }
    *ppv = nullptr;
    return E_NOINTERFACE;
}

HRESULT STDMETHODCALLTYPE DroidDeckMfStream::GetMediaSource(IMFMediaSource** ppMediaSource) {
    if (!ppMediaSource) return E_POINTER;
    EnterCriticalSection(&cs_);
    if (shutdown_) { LeaveCriticalSection(&cs_); return MF_E_SHUTDOWN; }
    *ppMediaSource = source_;
    source_->AddRef();
    LeaveCriticalSection(&cs_);
    return S_OK;
}

HRESULT DroidDeckMfStream::Start(const PROPVARIANT* varStart) {
    EnterCriticalSection(&cs_);
    if (shutdown_) { LeaveCriticalSection(&cs_); return MF_E_SHUTDOWN; }

    IMFMediaTypeHandler* handler = nullptr;
    if (SUCCEEDED(sd_->GetMediaTypeHandler(&handler)) && handler) {
        IMFMediaType* cur = nullptr;
        if (SUCCEEDED(handler->GetCurrentMediaType(&cur)) && cur) {
            UINT32 w = 0, h = 0;
            if (SUCCEEDED(MFGetAttributeSize(cur, MF_MT_FRAME_SIZE, &w, &h)) && w > 0 && h > 0) {
                width_ = w;
                height_ = h;
            }
            cur->Release();
        }
        handler->Release();
    }

    state_ = MF_STREAM_STATE_RUNNING;
    nextSampleTime_ = MFGetSystemTime();
    nextPaceTime_ = nextSampleTime_;
    if (!paceTimer_) {
        // CREATE_WAITABLE_TIMER_HIGH_RESOLUTION (0x00000002): precisão sub-ms no Win10 1803+/Win11
        paceTimer_ = CreateWaitableTimerExW(nullptr, nullptr, 0x00000002u, TIMER_ALL_ACCESS);
        if (!paceTimer_) paceTimer_ = CreateWaitableTimerW(nullptr, FALSE, nullptr);
    }
    HRESULT hr = queue_->QueueEventParamVar(MEStreamStarted, GUID_NULL, S_OK, varStart);
    LeaveCriticalSection(&cs_);
    return hr;
}

HRESULT DroidDeckMfStream::Stop() {
    EnterCriticalSection(&cs_);
    if (shutdown_) { LeaveCriticalSection(&cs_); return MF_E_SHUTDOWN; }
    state_ = MF_STREAM_STATE_STOPPED;
    HRESULT hr = queue_->QueueEventParamVar(MEStreamStopped, GUID_NULL, S_OK, nullptr);
    LeaveCriticalSection(&cs_);
    return hr;
}

HRESULT DroidDeckMfStream::Shutdown() {
    EnterCriticalSection(&cs_);
    if (!shutdown_) {
        shutdown_ = true;
        state_ = MF_STREAM_STATE_STOPPED;
        if (queue_) queue_->Shutdown();
        shm_.Close();
    }
    LeaveCriticalSection(&cs_);
    return S_OK;
}

HRESULT STDMETHODCALLTYPE DroidDeckMfStream::RequestSample(IUnknown* pToken) {
    EnterCriticalSection(&cs_);
    if (shutdown_) { LeaveCriticalSection(&cs_); return MF_E_SHUTDOWN; }
    if (state_ == MF_STREAM_STATE_STOPPED) { LeaveCriticalSection(&cs_); return MF_E_MEDIA_SOURCE_WRONGSTATE; }

    UINT32 w = width_;
    UINT32 h = height_;

    // Pacing preciso de 30.0 FPS (33.33ms) sem o jitter de 15.6ms do Sleep() padrão.
    LONGLONG now100ns = MFGetSystemTime();
    if (nextPaceTime_ > now100ns) {
        LONGLONG wait100ns = nextPaceTime_ - now100ns;
        if (wait100ns > kFrameDuration) wait100ns = kFrameDuration;
        HANDLE timer = paceTimer_;
        LeaveCriticalSection(&cs_);
        if (timer) {
            LARGE_INTEGER due{};
            due.QuadPart = -wait100ns;
            if (SetWaitableTimer(timer, &due, 0, nullptr, nullptr, FALSE)) {
                WaitForSingleObject(timer, 50);
            }
        } else {
            Sleep(static_cast<DWORD>(wait100ns / 10000));
        }
        EnterCriticalSection(&cs_);
        if (shutdown_ || state_ == MF_STREAM_STATE_STOPPED) {
            LeaveCriticalSection(&cs_);
            return MF_E_MEDIA_SOURCE_WRONGSTATE;
        }
        now100ns = MFGetSystemTime();
    }
    nextPaceTime_ = (now100ns > nextPaceTime_ + kFrameDuration)
        ? (now100ns + kFrameDuration)
        : (nextPaceTime_ + kFrameDuration);

    const DWORD bufSize = w * h * 3 / 2;
    IMFMediaBuffer* buffer = nullptr;
    HRESULT hr = MFCreateMemoryBuffer(bufSize, &buffer);
    if (FAILED(hr)) { LeaveCriticalSection(&cs_); return hr; }

    BYTE* data = nullptr;
    hr = buffer->Lock(&data, nullptr, nullptr);
    if (SUCCEEDED(hr) && data) {
        uint8_t* yPlane = data;
        uint8_t* uvPlane = data + static_cast<size_t>(w) * h;
        shm_.ReadNv12(yPlane, static_cast<int>(w), uvPlane, static_cast<int>(w), static_cast<int>(w), static_cast<int>(h));
        buffer->Unlock();
        buffer->SetCurrentLength(bufSize);
    }

    IMFSample* sample = nullptr;
    if (SUCCEEDED(hr)) hr = MFCreateSample(&sample);
    if (SUCCEEDED(hr) && sample) {
        sample->AddBuffer(buffer);
        LONGLONG now = MFGetSystemTime();
        if (now > nextSampleTime_) nextSampleTime_ = now;
        sample->SetSampleTime(nextSampleTime_);
        sample->SetSampleDuration(kFrameDuration);
        nextSampleTime_ += kFrameDuration;
        if (pToken) sample->SetUnknown(MFSampleExtension_Token, pToken);
        hr = queue_->QueueEventParamUnk(MEMediaSample, GUID_NULL, S_OK, sample);
        sample->Release();
    }
    buffer->Release();
    LeaveCriticalSection(&cs_);
    return hr;
}

// ---- DroidDeckMfSource impl ----

DroidDeckMfSource::DroidDeckMfSource() {
    ++g_dllRefCount;
    InitializeCriticalSection(&cs_);
}

DroidDeckMfSource::~DroidDeckMfSource() {
    Shutdown();
    if (stream_) stream_->Release();
    if (pd_) pd_->Release();
    if (sourceAttrs_) sourceAttrs_->Release();
    if (queue_) queue_->Release();
    DeleteCriticalSection(&cs_);
    --g_dllRefCount;
}

HRESULT DroidDeckMfSource::Init() {
    HRESULT hr = MFCreateEventQueue(&queue_);
    if (FAILED(hr)) return hr;

    hr = MFCreateAttributes(&sourceAttrs_, 4);
    if (FAILED(hr)) return hr;
    sourceAttrs_->SetString(MF_DEVSOURCE_ATTRIBUTE_FRIENDLY_NAME, kFriendlyName);
    sourceAttrs_->SetGUID(MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE, MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_GUID);
    sourceAttrs_->SetGUID(MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_CATEGORY, KSCATEGORY_VIDEO_CAMERA);
    sourceAttrs_->SetUINT32(MF_DEVICESTREAM_ATTRIBUTE_FRAMESOURCE_TYPES, kFrameSourceTypeColor);

    IMFMediaType* types[kFormatCount]{};
    for (DWORD i = 0; i < kFormatCount; ++i) {
        hr = CreateNv12MediaType(kFormats[i].width, kFormats[i].height, &types[i]);
        if (FAILED(hr)) {
            for (DWORD j = 0; j < i; ++j) types[j]->Release();
            return hr;
        }
    }

    IMFStreamDescriptor* sd = nullptr;
    hr = MFCreateStreamDescriptor(0, kFormatCount, types, &sd);
    for (DWORD i = 0; i < kFormatCount; ++i) types[i]->Release();
    if (FAILED(hr)) return hr;

    IMFMediaTypeHandler* handler = nullptr;
    if (SUCCEEDED(sd->GetMediaTypeHandler(&handler)) && handler) {
        IMFMediaType* defType = nullptr;
        if (SUCCEEDED(handler->GetMediaTypeByIndex(0, &defType)) && defType) {
            handler->SetCurrentMediaType(defType);
            defType->Release();
        }
        handler->Release();
    }

    sd->SetGUID(MF_DEVICESTREAM_STREAM_CATEGORY, PINNAME_VIDEO_CAPTURE);
    sd->SetUINT32(MF_DEVICESTREAM_STREAM_ID, 0);
    sd->SetUINT32(DD_MF_DEVICESTREAM_FRAMESERVER_SHARED, 1);
    sd->SetUINT32(MF_DEVICESTREAM_ATTRIBUTE_FRAMESOURCE_TYPES, kFrameSourceTypeColor);

    hr = MFCreatePresentationDescriptor(1, &sd, &pd_);
    if (SUCCEEDED(hr)) pd_->SelectStream(0);

    stream_ = new DroidDeckMfStream(this, sd);
    sd->Release();
    if (FAILED(hr)) return hr;
    return stream_->Init();
}

HRESULT STDMETHODCALLTYPE DroidDeckMfSource::Start(
    IMFPresentationDescriptor* pPD, const GUID* pguidTimeFormat, const PROPVARIANT* pvarStartPosition) {
    if (!pPD || !pvarStartPosition) return E_INVALIDARG;
    if (pguidTimeFormat && *pguidTimeFormat != GUID_NULL) return MF_E_UNSUPPORTED_TIME_FORMAT;

    EnterCriticalSection(&cs_);
    if (shutdown_) { LeaveCriticalSection(&cs_); return MF_E_SHUTDOWN; }

    PROPVARIANT startVar;
    PropVariantInit(&startVar);
    if (pvarStartPosition->vt == VT_EMPTY) {
        startVar.vt = VT_I8;
        startVar.hVal.QuadPart = MFGetSystemTime();
    } else {
        PropVariantCopy(&startVar, pvarStartPosition);
    }

    HRESULT hr = queue_->QueueEventParamVar(MESourceStarted, GUID_NULL, S_OK, &startVar);
    if (SUCCEEDED(hr) && stream_) {
        BOOL selected = FALSE;
        IMFStreamDescriptor* sd = nullptr;
        if (SUCCEEDED(pPD->GetStreamDescriptorByIndex(0, &selected, &sd))) {
            if (sd) sd->Release();
        }
        if (selected) {
            if (!streamReported_) {
                queue_->QueueEventParamUnk(MENewStream, GUID_NULL, S_OK, static_cast<IMFMediaStream2*>(stream_));
                streamReported_ = true;
            } else {
                queue_->QueueEventParamUnk(MEUpdatedStream, GUID_NULL, S_OK, static_cast<IMFMediaStream2*>(stream_));
            }
            stream_->Start(&startVar);
        }
    }
    PropVariantClear(&startVar);
    LeaveCriticalSection(&cs_);
    return hr;
}

HRESULT STDMETHODCALLTYPE DroidDeckMfSource::Stop() {
    EnterCriticalSection(&cs_);
    if (shutdown_) { LeaveCriticalSection(&cs_); return MF_E_SHUTDOWN; }
    if (stream_) stream_->Stop();
    HRESULT hr = queue_->QueueEventParamVar(MESourceStopped, GUID_NULL, S_OK, nullptr);
    LeaveCriticalSection(&cs_);
    return hr;
}

HRESULT STDMETHODCALLTYPE DroidDeckMfSource::Shutdown() {
    EnterCriticalSection(&cs_);
    if (!shutdown_) {
        shutdown_ = true;
        if (stream_) stream_->Shutdown();
        if (queue_) queue_->Shutdown();
    }
    LeaveCriticalSection(&cs_);
    return S_OK;
}

// ---- IMFActivate (entry point usado pelo Windows 11 FrameServer) ----
class DroidDeckMfActivate final : public IMFActivate {
public:
    DroidDeckMfActivate() : ref_(1) {
        ++g_dllRefCount;
        MFCreateAttributes(&attrs_, 4);
        if (attrs_) {
            attrs_->SetString(MF_DEVSOURCE_ATTRIBUTE_FRIENDLY_NAME, kFriendlyName);
            attrs_->SetGUID(MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE, MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_GUID);
        }
    }
    ~DroidDeckMfActivate() {
        if (source_) source_->Release();
        if (attrs_) attrs_->Release();
        --g_dllRefCount;
    }

    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** ppv) override {
        if (!ppv) return E_POINTER;
        if (riid == IID_IUnknown || riid == IID_IMFAttributes || riid == IID_IMFActivate) {
            *ppv = static_cast<IMFActivate*>(this);
            AddRef();
            return S_OK;
        }
        *ppv = nullptr;
        return E_NOINTERFACE;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return ++ref_; }
    ULONG STDMETHODCALLTYPE Release() override {
        ULONG r = --ref_;
        if (r == 0) delete this;
        return r;
    }

    // IMFActivate
    HRESULT STDMETHODCALLTYPE ActivateObject(REFIID riid, void** ppv) override {
        if (!ppv) return E_POINTER;
        if (!source_) {
            auto* src = new DroidDeckMfSource();
            HRESULT hr = src->Init();
            if (FAILED(hr)) { src->Release(); return hr; }
            source_ = src;
        }
        return source_->QueryInterface(riid, ppv);
    }
    HRESULT STDMETHODCALLTYPE ShutdownObject() override {
        if (source_) {
            source_->Shutdown();
            source_->Release();
            source_ = nullptr;
        }
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE DetachObject() override {
        if (source_) {
            source_->Release();
            source_ = nullptr;
        }
        return S_OK;
    }

    // IMFAttributes delegation
    HRESULT STDMETHODCALLTYPE GetItem(REFGUID k, PROPVARIANT* v) override { return attrs_->GetItem(k, v); }
    HRESULT STDMETHODCALLTYPE GetItemType(REFGUID k, MF_ATTRIBUTE_TYPE* t) override { return attrs_->GetItemType(k, t); }
    HRESULT STDMETHODCALLTYPE CompareItem(REFGUID k, REFPROPVARIANT v, BOOL* r) override { return attrs_->CompareItem(k, v, r); }
    HRESULT STDMETHODCALLTYPE Compare(IMFAttributes* o, MF_ATTRIBUTES_MATCH_TYPE t, BOOL* r) override { return attrs_->Compare(o, t, r); }
    HRESULT STDMETHODCALLTYPE GetUINT32(REFGUID k, UINT32* v) override { return attrs_->GetUINT32(k, v); }
    HRESULT STDMETHODCALLTYPE GetUINT64(REFGUID k, UINT64* v) override { return attrs_->GetUINT64(k, v); }
    HRESULT STDMETHODCALLTYPE GetDouble(REFGUID k, double* v) override { return attrs_->GetDouble(k, v); }
    HRESULT STDMETHODCALLTYPE GetGUID(REFGUID k, GUID* v) override { return attrs_->GetGUID(k, v); }
    HRESULT STDMETHODCALLTYPE GetStringLength(REFGUID k, UINT32* l) override { return attrs_->GetStringLength(k, l); }
    HRESULT STDMETHODCALLTYPE GetString(REFGUID k, LPWSTR s, UINT32 c, UINT32* l) override { return attrs_->GetString(k, s, c, l); }
    HRESULT STDMETHODCALLTYPE GetAllocatedString(REFGUID k, LPWSTR* s, UINT32* l) override { return attrs_->GetAllocatedString(k, s, l); }
    HRESULT STDMETHODCALLTYPE GetBlobSize(REFGUID k, UINT32* s) override { return attrs_->GetBlobSize(k, s); }
    HRESULT STDMETHODCALLTYPE GetBlob(REFGUID k, UINT8* b, UINT32 s, UINT32* l) override { return attrs_->GetBlob(k, b, s, l); }
    HRESULT STDMETHODCALLTYPE GetAllocatedBlob(REFGUID k, UINT8** b, UINT32* l) override { return attrs_->GetAllocatedBlob(k, b, l); }
    HRESULT STDMETHODCALLTYPE GetUnknown(REFGUID k, REFIID r, LPVOID* p) override { return attrs_->GetUnknown(k, r, p); }
    HRESULT STDMETHODCALLTYPE SetItem(REFGUID k, REFPROPVARIANT v) override { return attrs_->SetItem(k, v); }
    HRESULT STDMETHODCALLTYPE DeleteItem(REFGUID k) override { return attrs_->DeleteItem(k); }
    HRESULT STDMETHODCALLTYPE DeleteAllItems() override { return attrs_->DeleteAllItems(); }
    HRESULT STDMETHODCALLTYPE SetUINT32(REFGUID k, UINT32 v) override { return attrs_->SetUINT32(k, v); }
    HRESULT STDMETHODCALLTYPE SetUINT64(REFGUID k, UINT64 v) override { return attrs_->SetUINT64(k, v); }
    HRESULT STDMETHODCALLTYPE SetDouble(REFGUID k, double v) override { return attrs_->SetDouble(k, v); }
    HRESULT STDMETHODCALLTYPE SetGUID(REFGUID k, REFGUID v) override { return attrs_->SetGUID(k, v); }
    HRESULT STDMETHODCALLTYPE SetString(REFGUID k, LPCWSTR v) override { return attrs_->SetString(k, v); }
    HRESULT STDMETHODCALLTYPE SetBlob(REFGUID k, const UINT8* b, UINT32 s) override { return attrs_->SetBlob(k, b, s); }
    HRESULT STDMETHODCALLTYPE SetUnknown(REFGUID k, IUnknown* u) override { return attrs_->SetUnknown(k, u); }
    HRESULT STDMETHODCALLTYPE LockStore() override { return attrs_->LockStore(); }
    HRESULT STDMETHODCALLTYPE UnlockStore() override { return attrs_->UnlockStore(); }
    HRESULT STDMETHODCALLTYPE GetCount(UINT32* c) override { return attrs_->GetCount(c); }
    HRESULT STDMETHODCALLTYPE GetItemByIndex(UINT32 i, GUID* k, PROPVARIANT* v) override { return attrs_->GetItemByIndex(i, k, v); }
    HRESULT STDMETHODCALLTYPE CopyAllItems(IMFAttributes* d) override { return attrs_->CopyAllItems(d); }

private:
    std::atomic<ULONG> ref_;
    IMFAttributes* attrs_ = nullptr;
    DroidDeckMfSource* source_ = nullptr;
};

// ---- IClassFactory ----
class MfClassFactory final : public IClassFactory {
public:
    MfClassFactory() : ref_(1) { ++g_dllRefCount; }
    ~MfClassFactory() { --g_dllRefCount; }

    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** ppv) override {
        if (!ppv) return E_POINTER;
        if (riid == IID_IUnknown || riid == IID_IClassFactory) {
            *ppv = static_cast<IClassFactory*>(this);
            AddRef();
            return S_OK;
        }
        *ppv = nullptr;
        return E_NOINTERFACE;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return ++ref_; }
    ULONG STDMETHODCALLTYPE Release() override {
        ULONG r = --ref_;
        if (r == 0) delete this;
        return r;
    }

    HRESULT STDMETHODCALLTYPE CreateInstance(IUnknown* pUnkOuter, REFIID riid, void** ppv) override {
        if (pUnkOuter) return CLASS_E_NOAGGREGATION;
        auto* act = new DroidDeckMfActivate();
        HRESULT hr = act->QueryInterface(riid, ppv);
        act->Release();
        return hr;
    }
    HRESULT STDMETHODCALLTYPE LockServer(BOOL fLock) override {
        if (fLock) ++g_dllRefCount;
        else --g_dllRefCount;
        return S_OK;
    }

private:
    std::atomic<ULONG> ref_;
};

// ---- DLL Exports ----

BOOL APIENTRY DllMain(HMODULE hModule, DWORD reason, LPVOID) {
    if (reason == DLL_PROCESS_ATTACH) {
        g_hModule = hModule;
        DisableThreadLibraryCalls(hModule);
    }
    return TRUE;
}

STDAPI DllCanUnloadNow() {
    return (g_dllRefCount.load() == 0) ? S_OK : S_FALSE;
}

STDAPI DllGetClassObject(REFCLSID rclsid, REFIID riid, LPVOID* ppv) {
    if (rclsid != CLSID_DroidDeckMfCam) return CLASS_E_CLASSNOTAVAILABLE;
    auto* factory = new MfClassFactory();
    HRESULT hr = factory->QueryInterface(riid, ppv);
    factory->Release();
    return hr;
}

STDAPI DllRegisterServer() {
    wchar_t clsidStr[64]{};
    StringFromGUID2(CLSID_DroidDeckMfCam, clsidStr, 64);
    std::wstring keyPath = std::wstring(L"SOFTWARE\\Classes\\CLSID\\") + clsidStr;

    wchar_t modulePath[MAX_PATH]{};
    if (!GetModuleFileNameW(g_hModule, modulePath, MAX_PATH)) return HRESULT_FROM_WIN32(GetLastError());

    HKEY hKey = nullptr;
    LONG rc = RegCreateKeyExW(HKEY_LOCAL_MACHINE, keyPath.c_str(), 0, nullptr, 0, KEY_WRITE, nullptr, &hKey, nullptr);
    if (rc != ERROR_SUCCESS) return HRESULT_FROM_WIN32(rc);
    RegSetValueExW(hKey, nullptr, 0, REG_SZ, reinterpret_cast<const BYTE*>(kFriendlyName),
                   static_cast<DWORD>((wcslen(kFriendlyName) + 1) * sizeof(wchar_t)));

    HKEY hInproc = nullptr;
    rc = RegCreateKeyExW(hKey, L"InprocServer32", 0, nullptr, 0, KEY_WRITE, nullptr, &hInproc, nullptr);
    if (rc == ERROR_SUCCESS) {
        RegSetValueExW(hInproc, nullptr, 0, REG_SZ, reinterpret_cast<const BYTE*>(modulePath),
                       static_cast<DWORD>((wcslen(modulePath) + 1) * sizeof(wchar_t)));
        const wchar_t model[] = L"Both";
        RegSetValueExW(hInproc, L"ThreadingModel", 0, REG_SZ, reinterpret_cast<const BYTE*>(model), sizeof(model));
        RegCloseKey(hInproc);
    }
    RegCloseKey(hKey);
    return HRESULT_FROM_WIN32(rc);
}

STDAPI DllUnregisterServer() {
    wchar_t clsidStr[64]{};
    StringFromGUID2(CLSID_DroidDeckMfCam, clsidStr, 64);
    std::wstring keyPath = std::wstring(L"SOFTWARE\\Classes\\CLSID\\") + clsidStr;
    RegDeleteTreeW(HKEY_LOCAL_MACHINE, keyPath.c_str());
    return S_OK;
}
