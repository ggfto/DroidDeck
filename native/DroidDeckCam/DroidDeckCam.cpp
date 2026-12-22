// DirectShow Virtual Camera Filter DLL ("DroidDeck Camera")
// Target: Windows 10/11 x64, MSVC C++17 (sem dependência de DirectShow BaseClasses)
// Lê quadros BGRA32 de %ProgramData%\DroidDeck\Camera\frame.shm e entrega RGB32 @ 30fps.

#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <objbase.h>
#include <dshow.h>
#include <dvdmedia.h>

#include <atomic>
#include <cstring>
#include <thread>
#include <vector>

#include "../common/droiddeck_shm.h"

// {D4D0EC10-7A1B-4C8F-9E2A-31B5C7F9A001}
static const CLSID CLSID_DroidDeckDirectShowCam =
    {0xd4d0ec10, 0x7a1b, 0x4c8f, {0x9e, 0x2a, 0x31, 0xb5, 0xc7, 0xf9, 0xa0, 0x01}};

static constexpr wchar_t kFriendlyName[] = L"DroidDeck Camera";
static constexpr wchar_t kPinName[] = L"Capture";
static constexpr REFERENCE_TIME kFrameDuration = 333333; // ~30 fps (100ns units)

static HMODULE g_hModule = nullptr;
static std::atomic<long> g_dllRefCount{0};

struct FormatSpec {
    int width;
    int height;
};

static constexpr FormatSpec kFormats[] = {
    {1280, 720},
    {640, 480},
};
static constexpr int kFormatCount = sizeof(kFormats) / sizeof(kFormats[0]);

static void FreeMediaTypeFields(AM_MEDIA_TYPE& mt) {
    if (mt.cbFormat != 0 && mt.pbFormat != nullptr) {
        CoTaskMemFree(mt.pbFormat);
        mt.cbFormat = 0;
        mt.pbFormat = nullptr;
    }
    if (mt.pUnk != nullptr) {
        mt.pUnk->Release();
        mt.pUnk = nullptr;
    }
}

static void DeleteMediaTypePtr(AM_MEDIA_TYPE* pmt) {
    if (!pmt) return;
    FreeMediaTypeFields(*pmt);
    CoTaskMemFree(pmt);
}

static HRESULT InitRgb32MediaType(AM_MEDIA_TYPE* pmt, int w, int h) {
    if (!pmt) return E_POINTER;
    std::memset(pmt, 0, sizeof(AM_MEDIA_TYPE));
    auto* vih = static_cast<VIDEOINFOHEADER*>(CoTaskMemAlloc(sizeof(VIDEOINFOHEADER)));
    if (!vih) return E_OUTOFMEMORY;
    std::memset(vih, 0, sizeof(VIDEOINFOHEADER));

    vih->rcSource = {0, 0, w, h};
    vih->rcTarget = {0, 0, w, h};
    vih->AvgTimePerFrame = kFrameDuration;
    vih->dwBitRate = static_cast<DWORD>(static_cast<uint64_t>(w) * h * 32 * 30);
    vih->bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
    vih->bmiHeader.biWidth = w;
    vih->bmiHeader.biHeight = h; // positivo = bottom-up RGB32 (padrão DirectShow)
    vih->bmiHeader.biPlanes = 1;
    vih->bmiHeader.biBitCount = 32;
    vih->bmiHeader.biCompression = BI_RGB;
    vih->bmiHeader.biSizeImage = static_cast<DWORD>(w * h * 4);

    pmt->majortype = MEDIATYPE_Video;
    pmt->subtype = MEDIASUBTYPE_RGB32;
    pmt->bFixedSizeSamples = TRUE;
    pmt->bTemporalCompression = FALSE;
    pmt->lSampleSize = vih->bmiHeader.biSizeImage;
    pmt->formattype = FORMAT_VideoInfo;
    pmt->cbFormat = sizeof(VIDEOINFOHEADER);
    pmt->pbFormat = reinterpret_cast<BYTE*>(vih);
    return S_OK;
}

static HRESULT CopyMediaTypeTo(AM_MEDIA_TYPE* dst, const AM_MEDIA_TYPE* src) {
    if (!dst || !src) return E_POINTER;
    *dst = *src;
    if (src->cbFormat > 0 && src->pbFormat) {
        dst->pbFormat = static_cast<BYTE*>(CoTaskMemAlloc(src->cbFormat));
        if (!dst->pbFormat) return E_OUTOFMEMORY;
        std::memcpy(dst->pbFormat, src->pbFormat, src->cbFormat);
    } else {
        dst->pbFormat = nullptr;
        dst->cbFormat = 0;
    }
    if (dst->pUnk) dst->pUnk->AddRef();
    return S_OK;
}

class DroidDeckFilter;
class DroidDeckPin;

// ---- IEnumMediaTypes ----
class MediaTypeEnum final : public IEnumMediaTypes {
public:
    explicit MediaTypeEnum(int idx = 0) : ref_(1), index_(idx) { ++g_dllRefCount; }
    ~MediaTypeEnum() { --g_dllRefCount; }

    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** ppv) override {
        if (!ppv) return E_POINTER;
        if (riid == IID_IUnknown || riid == IID_IEnumMediaTypes) {
            *ppv = static_cast<IEnumMediaTypes*>(this);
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

    HRESULT STDMETHODCALLTYPE Next(ULONG cMediaTypes, AM_MEDIA_TYPE** ppMediaTypes, ULONG* pcFetched) override {
        if (!ppMediaTypes) return E_POINTER;
        ULONG fetched = 0;
        while (fetched < cMediaTypes && index_ < kFormatCount) {
            auto* mt = static_cast<AM_MEDIA_TYPE*>(CoTaskMemAlloc(sizeof(AM_MEDIA_TYPE)));
            if (!mt) return E_OUTOFMEMORY;
            if (FAILED(InitRgb32MediaType(mt, kFormats[index_].width, kFormats[index_].height))) {
                CoTaskMemFree(mt);
                return E_OUTOFMEMORY;
            }
            ppMediaTypes[fetched++] = mt;
            ++index_;
        }
        if (pcFetched) *pcFetched = fetched;
        return (fetched == cMediaTypes) ? S_OK : S_FALSE;
    }
    HRESULT STDMETHODCALLTYPE Skip(ULONG c) override {
        index_ += static_cast<int>(c);
        return (index_ <= kFormatCount) ? S_OK : S_FALSE;
    }
    HRESULT STDMETHODCALLTYPE Reset() override { index_ = 0; return S_OK; }
    HRESULT STDMETHODCALLTYPE Clone(IEnumMediaTypes** ppEnum) override {
        if (!ppEnum) return E_POINTER;
        *ppEnum = new MediaTypeEnum(index_);
        return S_OK;
    }

private:
    std::atomic<ULONG> ref_;
    int index_;
};

// ---- IEnumPins ----
class SinglePinEnum final : public IEnumPins {
public:
    SinglePinEnum(IPin* pin, int idx = 0) : ref_(1), pin_(pin), index_(idx) {
        ++g_dllRefCount;
        if (pin_) pin_->AddRef();
    }
    ~SinglePinEnum() {
        if (pin_) pin_->Release();
        --g_dllRefCount;
    }

    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** ppv) override {
        if (!ppv) return E_POINTER;
        if (riid == IID_IUnknown || riid == IID_IEnumPins) {
            *ppv = static_cast<IEnumPins*>(this);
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

    HRESULT STDMETHODCALLTYPE Next(ULONG cPins, IPin** ppPins, ULONG* pcFetched) override {
        if (!ppPins) return E_POINTER;
        ULONG fetched = 0;
        if (cPins > 0 && index_ == 0 && pin_) {
            ppPins[0] = pin_;
            pin_->AddRef();
            fetched = 1;
            index_ = 1;
        }
        if (pcFetched) *pcFetched = fetched;
        return (fetched == cPins) ? S_OK : S_FALSE;
    }
    HRESULT STDMETHODCALLTYPE Skip(ULONG c) override {
        index_ += static_cast<int>(c);
        return (index_ <= 1) ? S_OK : S_FALSE;
    }
    HRESULT STDMETHODCALLTYPE Reset() override { index_ = 0; return S_OK; }
    HRESULT STDMETHODCALLTYPE Clone(IEnumPins** ppEnum) override {
        if (!ppEnum) return E_POINTER;
        *ppEnum = new SinglePinEnum(pin_, index_);
        return S_OK;
    }

private:
    std::atomic<ULONG> ref_;
    IPin* pin_;
    int index_;
};

// ---- Output Pin (IPin + IAMStreamConfig + IKsPropertySet) ----
class DroidDeckPin final : public IPin, public IAMStreamConfig, public IKsPropertySet {
public:
    explicit DroidDeckPin(DroidDeckFilter* filter);
    ~DroidDeckPin();

    // IUnknown
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** ppv) override;
    ULONG STDMETHODCALLTYPE AddRef() override;
    ULONG STDMETHODCALLTYPE Release() override;

    // IPin
    HRESULT STDMETHODCALLTYPE Connect(IPin* pReceivePin, const AM_MEDIA_TYPE* pmt) override;
    HRESULT STDMETHODCALLTYPE ReceiveConnection(IPin*, const AM_MEDIA_TYPE*) override { return E_UNEXPECTED; }
    HRESULT STDMETHODCALLTYPE Disconnect() override;
    HRESULT STDMETHODCALLTYPE ConnectedTo(IPin** pPin) override;
    HRESULT STDMETHODCALLTYPE ConnectionMediaType(AM_MEDIA_TYPE* pmt) override;
    HRESULT STDMETHODCALLTYPE QueryPinInfo(PIN_INFO* pInfo) override;
    HRESULT STDMETHODCALLTYPE QueryDirection(PIN_DIRECTION* pPinDir) override {
        if (!pPinDir) return E_POINTER;
        *pPinDir = PINDIR_OUTPUT;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE QueryId(LPWSTR* Id) override {
        if (!Id) return E_POINTER;
        size_t bytes = (wcslen(kPinName) + 1) * sizeof(wchar_t);
        *Id = static_cast<LPWSTR>(CoTaskMemAlloc(bytes));
        if (!*Id) return E_OUTOFMEMORY;
        std::memcpy(*Id, kPinName, bytes);
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE QueryAccept(const AM_MEDIA_TYPE* pmt) override;
    HRESULT STDMETHODCALLTYPE EnumMediaTypes(IEnumMediaTypes** ppEnum) override {
        if (!ppEnum) return E_POINTER;
        *ppEnum = new MediaTypeEnum();
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE QueryInternalConnections(IPin**, ULONG*) override { return E_NOTIMPL; }
    HRESULT STDMETHODCALLTYPE EndOfStream() override { return S_OK; }
    HRESULT STDMETHODCALLTYPE BeginFlush() override { return S_OK; }
    HRESULT STDMETHODCALLTYPE EndFlush() override { return S_OK; }
    HRESULT STDMETHODCALLTYPE NewSegment(REFERENCE_TIME, REFERENCE_TIME, double) override { return S_OK; }

    // IAMStreamConfig
    HRESULT STDMETHODCALLTYPE SetFormat(AM_MEDIA_TYPE* pmt) override;
    HRESULT STDMETHODCALLTYPE GetFormat(AM_MEDIA_TYPE** ppmt) override;
    HRESULT STDMETHODCALLTYPE GetNumberOfCapabilities(int* piCount, int* piSize) override {
        if (!piCount || !piSize) return E_POINTER;
        *piCount = kFormatCount;
        *piSize = sizeof(VIDEO_STREAM_CONFIG_CAPS);
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE GetStreamCaps(int iIndex, AM_MEDIA_TYPE** ppmt, BYTE* pSCC) override;

    // IKsPropertySet (necessário para apps reconhecerem PIN_CATEGORY_CAPTURE)
    HRESULT STDMETHODCALLTYPE Set(REFGUID, DWORD, LPVOID, DWORD, LPVOID, DWORD) override { return E_NOTIMPL; }
    HRESULT STDMETHODCALLTYPE Get(REFGUID guidPropSet, DWORD dwPropID, LPVOID, DWORD,
                                  LPVOID pPropData, DWORD cbPropData, DWORD* pcbReturned) override {
        if (guidPropSet != AMPROPSETID_Pin) return E_PROP_SET_UNSUPPORTED;
        if (dwPropID != AMPROPERTY_PIN_CATEGORY) return E_PROP_ID_UNSUPPORTED;
        if (pcbReturned) *pcbReturned = sizeof(GUID);
        if (!pPropData) return S_OK;
        if (cbPropData < sizeof(GUID)) return E_UNEXPECTED;
        *static_cast<GUID*>(pPropData) = PIN_CATEGORY_CAPTURE;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE QuerySupported(REFGUID guidPropSet, DWORD dwPropID, DWORD* pTypeSupport) override {
        if (guidPropSet != AMPROPSETID_Pin) return E_PROP_SET_UNSUPPORTED;
        if (dwPropID != AMPROPERTY_PIN_CATEGORY) return E_PROP_ID_UNSUPPORTED;
        if (pTypeSupport) *pTypeSupport = KSPROPERTY_SUPPORT_GET;
        return S_OK;
    }

    // Controle de streaming chamado pelo filtro
    HRESULT StartStreaming();
    HRESULT StopStreaming();

private:
    bool ValidateMediaType(const AM_MEDIA_TYPE* pmt, int* outW, int* outH) const;
    void StreamThreadMain();

    DroidDeckFilter* filter_;
    CRITICAL_SECTION cs_;
    IPin* connected_ = nullptr;
    IMemInputPin* inputPin_ = nullptr;
    IMemAllocator* allocator_ = nullptr;
    AM_MEDIA_TYPE mt_{};
    int width_ = kFormats[0].width;
    int height_ = kFormats[0].height;

    std::atomic<bool> running_{false};
    std::thread worker_;
    droiddeck::ShmReader shm_;
};

// ---- Filter (IBaseFilter + IAMFilterMiscFlags) ----
class DroidDeckFilter final : public IBaseFilter, public IAMFilterMiscFlags {
public:
    DroidDeckFilter() : ref_(1), state_(State_Stopped) {
        ++g_dllRefCount;
        InitializeCriticalSection(&cs_);
        pin_ = new DroidDeckPin(this);
    }
    ~DroidDeckFilter() {
        pin_->StopStreaming();
        delete pin_;
        if (clock_) clock_->Release();
        DeleteCriticalSection(&cs_);
        --g_dllRefCount;
    }

    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** ppv) override {
        if (!ppv) return E_POINTER;
        if (riid == IID_IUnknown || riid == IID_IPersist || riid == IID_IMediaFilter || riid == IID_IBaseFilter) {
            *ppv = static_cast<IBaseFilter*>(this);
            AddRef();
            return S_OK;
        }
        if (riid == IID_IAMFilterMiscFlags) {
            *ppv = static_cast<IAMFilterMiscFlags*>(this);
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

    // IPersist
    HRESULT STDMETHODCALLTYPE GetClassID(CLSID* pClassID) override {
        if (!pClassID) return E_POINTER;
        *pClassID = CLSID_DroidDeckDirectShowCam;
        return S_OK;
    }

    // IMediaFilter
    HRESULT STDMETHODCALLTYPE Stop() override {
        EnterCriticalSection(&cs_);
        state_ = State_Stopped;
        LeaveCriticalSection(&cs_);
        return pin_->StopStreaming();
    }
    HRESULT STDMETHODCALLTYPE Pause() override {
        EnterCriticalSection(&cs_);
        state_ = State_Paused;
        LeaveCriticalSection(&cs_);
        return pin_->StartStreaming();
    }
    HRESULT STDMETHODCALLTYPE Run(REFERENCE_TIME) override {
        EnterCriticalSection(&cs_);
        state_ = State_Running;
        LeaveCriticalSection(&cs_);
        return pin_->StartStreaming();
    }
    HRESULT STDMETHODCALLTYPE GetState(DWORD, FILTER_STATE* State) override {
        if (!State) return E_POINTER;
        EnterCriticalSection(&cs_);
        *State = state_;
        LeaveCriticalSection(&cs_);
        return (state_ == State_Paused) ? VFW_S_CANT_CUE : S_OK;
    }
    HRESULT STDMETHODCALLTYPE SetSyncSource(IReferenceClock* pClock) override {
        EnterCriticalSection(&cs_);
        if (clock_) clock_->Release();
        clock_ = pClock;
        if (clock_) clock_->AddRef();
        LeaveCriticalSection(&cs_);
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE GetSyncSource(IReferenceClock** pClock) override {
        if (!pClock) return E_POINTER;
        EnterCriticalSection(&cs_);
        *pClock = clock_;
        if (clock_) clock_->AddRef();
        LeaveCriticalSection(&cs_);
        return S_OK;
    }

    // IBaseFilter
    HRESULT STDMETHODCALLTYPE EnumPins(IEnumPins** ppEnum) override {
        if (!ppEnum) return E_POINTER;
        *ppEnum = new SinglePinEnum(pin_);
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE FindPin(LPCWSTR Id, IPin** ppPin) override {
        if (!ppPin) return E_POINTER;
        if (Id && wcscmp(Id, kPinName) == 0) {
            *ppPin = pin_;
            pin_->AddRef();
            return S_OK;
        }
        *ppPin = nullptr;
        return VFW_E_NOT_FOUND;
    }
    HRESULT STDMETHODCALLTYPE QueryFilterInfo(FILTER_INFO* pInfo) override {
        if (!pInfo) return E_POINTER;
        wcsncpy_s(pInfo->achName, name_, _TRUNCATE);
        pInfo->pGraph = graph_;
        if (graph_) graph_->AddRef();
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE JoinFilterGraph(IFilterGraph* pGraph, LPCWSTR pName) override {
        EnterCriticalSection(&cs_);
        graph_ = pGraph; // weak ref per DirectShow spec
        if (pName) wcsncpy_s(name_, pName, _TRUNCATE);
        else name_[0] = 0;
        LeaveCriticalSection(&cs_);
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE QueryVendorInfo(LPWSTR* pVendorInfo) override {
        if (!pVendorInfo) return E_POINTER;
        *pVendorInfo = nullptr;
        return E_NOTIMPL;
    }

    // IAMFilterMiscFlags
    ULONG STDMETHODCALLTYPE GetMiscFlags() override { return AM_FILTER_MISC_FLAGS_IS_SOURCE; }

private:
    std::atomic<ULONG> ref_;
    CRITICAL_SECTION cs_;
    FILTER_STATE state_;
    IFilterGraph* graph_ = nullptr;
    IReferenceClock* clock_ = nullptr;
    wchar_t name_[MAX_FILTER_NAME]{};
    DroidDeckPin* pin_ = nullptr;
};

// ---- DroidDeckPin implementation ----

DroidDeckPin::DroidDeckPin(DroidDeckFilter* filter) : filter_(filter) {
    InitializeCriticalSection(&cs_);
    InitRgb32MediaType(&mt_, width_, height_);
}

DroidDeckPin::~DroidDeckPin() {
    StopStreaming();
    Disconnect();
    FreeMediaTypeFields(mt_);
    DeleteCriticalSection(&cs_);
}

HRESULT STDMETHODCALLTYPE DroidDeckPin::QueryInterface(REFIID riid, void** ppv) {
    if (!ppv) return E_POINTER;
    if (riid == IID_IUnknown || riid == IID_IPin) {
        *ppv = static_cast<IPin*>(this);
        AddRef();
        return S_OK;
    }
    if (riid == IID_IAMStreamConfig) {
        *ppv = static_cast<IAMStreamConfig*>(this);
        AddRef();
        return S_OK;
    }
    if (riid == IID_IKsPropertySet) {
        *ppv = static_cast<IKsPropertySet*>(this);
        AddRef();
        return S_OK;
    }
    *ppv = nullptr;
    return E_NOINTERFACE;
}

ULONG STDMETHODCALLTYPE DroidDeckPin::AddRef() { return filter_->AddRef(); }
ULONG STDMETHODCALLTYPE DroidDeckPin::Release() { return filter_->Release(); }

bool DroidDeckPin::ValidateMediaType(const AM_MEDIA_TYPE* pmt, int* outW, int* outH) const {
    if (!pmt) return false;
    if (pmt->majortype != MEDIATYPE_Video || pmt->subtype != MEDIASUBTYPE_RGB32) return false;
    if (pmt->formattype != FORMAT_VideoInfo || !pmt->pbFormat || pmt->cbFormat < sizeof(VIDEOINFOHEADER))
        return false;
    const auto* vih = reinterpret_cast<const VIDEOINFOHEADER*>(pmt->pbFormat);
    int w = vih->bmiHeader.biWidth;
    int h = std::abs(vih->bmiHeader.biHeight);
    if (w <= 0 || h <= 0 || w > droiddeck::kShmMaxWidth || h > droiddeck::kShmMaxHeight) return false;
    if (vih->bmiHeader.biBitCount != 32) return false;
    if (outW) *outW = w;
    if (outH) *outH = h;
    return true;
}

HRESULT STDMETHODCALLTYPE DroidDeckPin::QueryAccept(const AM_MEDIA_TYPE* pmt) {
    return ValidateMediaType(pmt, nullptr, nullptr) ? S_OK : S_FALSE;
}

HRESULT STDMETHODCALLTYPE DroidDeckPin::Connect(IPin* pReceivePin, const AM_MEDIA_TYPE* pmt) {
    if (!pReceivePin) return E_POINTER;
    EnterCriticalSection(&cs_);
    if (connected_) {
        LeaveCriticalSection(&cs_);
        return VFW_E_ALREADY_CONNECTED;
    }

    AM_MEDIA_TYPE tryMt{};
    int w = width_, h = height_;
    if (pmt) {
        if (!ValidateMediaType(pmt, &w, &h)) {
            LeaveCriticalSection(&cs_);
            return VFW_E_TYPE_NOT_ACCEPTED;
        }
        CopyMediaTypeTo(&tryMt, pmt);
    } else {
        InitRgb32MediaType(&tryMt, width_, height_);
    }

    HRESULT hr = pReceivePin->ReceiveConnection(this, &tryMt);
    if (FAILED(hr)) {
        FreeMediaTypeFields(tryMt);
        LeaveCriticalSection(&cs_);
        return hr;
    }

    IMemInputPin* memIn = nullptr;
    hr = pReceivePin->QueryInterface(IID_IMemInputPin, reinterpret_cast<void**>(&memIn));
    if (FAILED(hr) || !memIn) {
        pReceivePin->Disconnect();
        FreeMediaTypeFields(tryMt);
        LeaveCriticalSection(&cs_);
        return VFW_E_NO_TRANSPORT;
    }

    IMemAllocator* alloc = nullptr;
    hr = memIn->GetAllocator(&alloc);
    if (FAILED(hr) || !alloc) {
        hr = CoCreateInstance(CLSID_MemoryAllocator, nullptr, CLSCTX_INPROC_SERVER,
                              IID_IMemAllocator, reinterpret_cast<void**>(&alloc));
    }
    if (FAILED(hr) || !alloc) {
        memIn->Release();
        pReceivePin->Disconnect();
        FreeMediaTypeFields(tryMt);
        LeaveCriticalSection(&cs_);
        return E_FAIL;
    }

    ALLOCATOR_PROPERTIES req{}, actual{};
    req.cBuffers = 2;
    req.cbBuffer = w * h * 4;
    req.cbAlign = 16;
    req.cbPrefix = 0;
    hr = alloc->SetProperties(&req, &actual);
    if (SUCCEEDED(hr)) hr = memIn->NotifyAllocator(alloc, FALSE);
    if (FAILED(hr)) {
        alloc->Release();
        memIn->Release();
        pReceivePin->Disconnect();
        FreeMediaTypeFields(tryMt);
        LeaveCriticalSection(&cs_);
        return hr;
    }

    FreeMediaTypeFields(mt_);
    mt_ = tryMt;
    width_ = w;
    height_ = h;
    connected_ = pReceivePin;
    connected_->AddRef();
    inputPin_ = memIn;
    allocator_ = alloc;
    LeaveCriticalSection(&cs_);
    return S_OK;
}

HRESULT STDMETHODCALLTYPE DroidDeckPin::Disconnect() {
    StopStreaming();
    EnterCriticalSection(&cs_);
    if (allocator_) { allocator_->Decommit(); allocator_->Release(); allocator_ = nullptr; }
    if (inputPin_) { inputPin_->Release(); inputPin_ = nullptr; }
    if (connected_) { connected_->Release(); connected_ = nullptr; }
    LeaveCriticalSection(&cs_);
    return S_OK;
}

HRESULT STDMETHODCALLTYPE DroidDeckPin::ConnectedTo(IPin** pPin) {
    if (!pPin) return E_POINTER;
    EnterCriticalSection(&cs_);
    *pPin = connected_;
    if (connected_) connected_->AddRef();
    LeaveCriticalSection(&cs_);
    return (*pPin) ? S_OK : VFW_E_NOT_CONNECTED;
}

HRESULT STDMETHODCALLTYPE DroidDeckPin::ConnectionMediaType(AM_MEDIA_TYPE* pmt) {
    if (!pmt) return E_POINTER;
    EnterCriticalSection(&cs_);
    if (!connected_) {
        LeaveCriticalSection(&cs_);
        return VFW_E_NOT_CONNECTED;
    }
    HRESULT hr = CopyMediaTypeTo(pmt, &mt_);
    LeaveCriticalSection(&cs_);
    return hr;
}

HRESULT STDMETHODCALLTYPE DroidDeckPin::QueryPinInfo(PIN_INFO* pInfo) {
    if (!pInfo) return E_POINTER;
    pInfo->pFilter = filter_;
    filter_->AddRef();
    pInfo->dir = PINDIR_OUTPUT;
    wcsncpy_s(pInfo->achName, kPinName, _TRUNCATE);
    return S_OK;
}

HRESULT STDMETHODCALLTYPE DroidDeckPin::SetFormat(AM_MEDIA_TYPE* pmt) {
    if (!pmt) return E_POINTER;
    int w = 0, h = 0;
    if (!ValidateMediaType(pmt, &w, &h)) return VFW_E_INVALIDMEDIATYPE;
    EnterCriticalSection(&cs_);
    if (connected_) {
        LeaveCriticalSection(&cs_);
        return VFW_E_ALREADY_CONNECTED;
    }
    FreeMediaTypeFields(mt_);
    CopyMediaTypeTo(&mt_, pmt);
    width_ = w;
    height_ = h;
    LeaveCriticalSection(&cs_);
    return S_OK;
}

HRESULT STDMETHODCALLTYPE DroidDeckPin::GetFormat(AM_MEDIA_TYPE** ppmt) {
    if (!ppmt) return E_POINTER;
    auto* mt = static_cast<AM_MEDIA_TYPE*>(CoTaskMemAlloc(sizeof(AM_MEDIA_TYPE)));
    if (!mt) return E_OUTOFMEMORY;
    EnterCriticalSection(&cs_);
    HRESULT hr = CopyMediaTypeTo(mt, &mt_);
    LeaveCriticalSection(&cs_);
    if (FAILED(hr)) { CoTaskMemFree(mt); return hr; }
    *ppmt = mt;
    return S_OK;
}

HRESULT STDMETHODCALLTYPE DroidDeckPin::GetStreamCaps(int iIndex, AM_MEDIA_TYPE** ppmt, BYTE* pSCC) {
    if (iIndex < 0 || iIndex >= kFormatCount) return S_FALSE;
    if (!ppmt || !pSCC) return E_POINTER;
    int w = kFormats[iIndex].width;
    int h = kFormats[iIndex].height;
    auto* mt = static_cast<AM_MEDIA_TYPE*>(CoTaskMemAlloc(sizeof(AM_MEDIA_TYPE)));
    if (!mt) return E_OUTOFMEMORY;
    if (FAILED(InitRgb32MediaType(mt, w, h))) { CoTaskMemFree(mt); return E_OUTOFMEMORY; }
    *ppmt = mt;

    auto* caps = reinterpret_cast<VIDEO_STREAM_CONFIG_CAPS*>(pSCC);
    std::memset(caps, 0, sizeof(VIDEO_STREAM_CONFIG_CAPS));
    caps->guid = FORMAT_VideoInfo;
    caps->VideoStandard = AnalogVideo_None;
    caps->InputSize = {w, h};
    caps->MinCroppingSize = {w, h};
    caps->MaxCroppingSize = {w, h};
    caps->CropGranularityX = 1;
    caps->CropGranularityY = 1;
    caps->MinOutputSize = {w, h};
    caps->MaxOutputSize = {w, h};
    caps->OutputGranularityX = 1;
    caps->OutputGranularityY = 1;
    caps->MinFrameInterval = kFrameDuration;
    caps->MaxFrameInterval = kFrameDuration * 2;
    caps->MinBitsPerSecond = w * h * 32 * 15;
    caps->MaxBitsPerSecond = w * h * 32 * 30;
    return S_OK;
}

HRESULT DroidDeckPin::StartStreaming() {
    EnterCriticalSection(&cs_);
    if (running_.load() || !connected_ || !allocator_ || !inputPin_) {
        LeaveCriticalSection(&cs_);
        return S_OK;
    }
    HRESULT hr = allocator_->Commit();
    if (FAILED(hr)) {
        LeaveCriticalSection(&cs_);
        return hr;
    }
    running_.store(true);
    worker_ = std::thread(&DroidDeckPin::StreamThreadMain, this);
    LeaveCriticalSection(&cs_);
    return S_OK;
}

HRESULT DroidDeckPin::StopStreaming() {
    if (!running_.exchange(false)) return S_OK;
    EnterCriticalSection(&cs_);
    if (allocator_) allocator_->Decommit();
    LeaveCriticalSection(&cs_);
    if (worker_.joinable()) worker_.join();
    return S_OK;
}

void DroidDeckPin::StreamThreadMain() {
    REFERENCE_TIME frameIdx = 0;
    LARGE_INTEGER freq{}, nextTick{};
    QueryPerformanceFrequency(&freq);
    QueryPerformanceCounter(&nextTick);
    const LONGLONG stepTicks = freq.QuadPart / 30;

    while (running_.load()) {
        IMediaSample* sample = nullptr;
        HRESULT hr = allocator_->GetBuffer(&sample, nullptr, nullptr, 0);
        if (FAILED(hr) || !sample) {
            if (!running_.load()) break;
            Sleep(10);
            continue;
        }

        BYTE* ptr = nullptr;
        if (SUCCEEDED(sample->GetPointer(&ptr)) && ptr) {
            long bufSize = sample->GetSize();
            long needed = static_cast<long>(width_) * height_ * 4;
            if (bufSize >= needed) {
                bool bottomUp = true;
                if (mt_.pbFormat && mt_.cbFormat >= sizeof(VIDEOINFOHEADER)) {
                    bottomUp = reinterpret_cast<const VIDEOINFOHEADER*>(mt_.pbFormat)->bmiHeader.biHeight > 0;
                }
                shm_.ReadBgra32(ptr, width_, height_, width_ * 4, bottomUp);
                sample->SetActualDataLength(needed);
                REFERENCE_TIME start = frameIdx * kFrameDuration;
                REFERENCE_TIME end = start + kFrameDuration;
                sample->SetTime(&start, &end);
                sample->SetSyncPoint(TRUE);
                ++frameIdx;
                hr = inputPin_->Receive(sample);
                if (hr != S_OK) {
                    sample->Release();
                    break;
                }
            }
        }
        sample->Release();

        nextTick.QuadPart += stepTicks;
        LARGE_INTEGER now{};
        QueryPerformanceCounter(&now);
        LONGLONG remainMs = (nextTick.QuadPart - now.QuadPart) * 1000 / freq.QuadPart;
        if (remainMs > 1 && remainMs < 100) {
            Sleep(static_cast<DWORD>(remainMs));
        } else if (remainMs < -100) {
            nextTick = now;
        }
    }
}

// ---- IClassFactory ----
class DroidDeckClassFactory final : public IClassFactory {
public:
    DroidDeckClassFactory() : ref_(1) { ++g_dllRefCount; }
    ~DroidDeckClassFactory() { --g_dllRefCount; }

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
        auto* filter = new DroidDeckFilter();
        HRESULT hr = filter->QueryInterface(riid, ppv);
        filter->Release();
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
    if (rclsid != CLSID_DroidDeckDirectShowCam) return CLASS_E_CLASSNOTAVAILABLE;
    auto* factory = new DroidDeckClassFactory();
    HRESULT hr = factory->QueryInterface(riid, ppv);
    factory->Release();
    return hr;
}

static HRESULT RegisterComServer(bool reg) {
    wchar_t clsidStr[64]{};
    StringFromGUID2(CLSID_DroidDeckDirectShowCam, clsidStr, 64);
    std::wstring keyPath = std::wstring(L"CLSID\\") + clsidStr;

    if (!reg) {
        RegDeleteTreeW(HKEY_CLASSES_ROOT, keyPath.c_str());
        return S_OK;
    }

    wchar_t modulePath[MAX_PATH]{};
    if (!GetModuleFileNameW(g_hModule, modulePath, MAX_PATH)) return HRESULT_FROM_WIN32(GetLastError());

    HKEY hKey = nullptr;
    LONG rc = RegCreateKeyExW(HKEY_CLASSES_ROOT, keyPath.c_str(), 0, nullptr, 0, KEY_WRITE, nullptr, &hKey, nullptr);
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

STDAPI DllRegisterServer() {
    HRESULT hr = RegisterComServer(true);
    if (FAILED(hr)) return hr;

    bool initCom = SUCCEEDED(CoInitializeEx(nullptr, COINIT_MULTITHREADED));
    IFilterMapper2* mapper = nullptr;
    hr = CoCreateInstance(CLSID_FilterMapper2, nullptr, CLSCTX_INPROC_SERVER,
                          IID_IFilterMapper2, reinterpret_cast<void**>(&mapper));
    if (SUCCEEDED(hr) && mapper) {
        REGPINTYPES pinTypes = {&MEDIATYPE_Video, &MEDIASUBTYPE_RGB32};
        REGFILTERPINS2 pinReg{};
        pinReg.dwFlags = REG_PINFLAG_B_OUTPUT;
        pinReg.cInstances = 1;
        pinReg.nMediaTypes = 1;
        pinReg.lpMediaType = &pinTypes;
        pinReg.clsPinCategory = &PIN_CATEGORY_CAPTURE;

        REGFILTER2 rf2{};
        rf2.dwVersion = 2;
        rf2.dwMerit = MERIT_DO_NOT_USE;
        rf2.cPins2 = 1;
        rf2.rgPins2 = &pinReg;

        hr = mapper->RegisterFilter(
            CLSID_DroidDeckDirectShowCam,
            kFriendlyName,
            nullptr,
            &CLSID_VideoInputDeviceCategory,
            kFriendlyName,
            &rf2);
        mapper->Release();
    }
    if (initCom) CoUninitialize();
    return hr;
}

STDAPI DllUnregisterServer() {
    bool initCom = SUCCEEDED(CoInitializeEx(nullptr, COINIT_MULTITHREADED));
    IFilterMapper2* mapper = nullptr;
    if (SUCCEEDED(CoCreateInstance(CLSID_FilterMapper2, nullptr, CLSCTX_INPROC_SERVER,
                                   IID_IFilterMapper2, reinterpret_cast<void**>(&mapper))) && mapper) {
        mapper->UnregisterFilter(&CLSID_VideoInputDeviceCategory, kFriendlyName, CLSID_DroidDeckDirectShowCam);
        mapper->Release();
    }
    if (initCom) CoUninitialize();
    return RegisterComServer(false);
}
