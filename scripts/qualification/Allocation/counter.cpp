// Use the callback implementations and COM declarations from the pinned
// dotnet/runtime test profiler. Only Gateway in the instrumented lab loads this.
#include "profiler.h"
#include <cstring>

// The test profiler only needs equality from the runtime platform library.
extern "C" bool minipal_guid_equals(const GUID* a, const GUID* b) {
    return std::memcmp(a, b, sizeof(GUID)) == 0;
}

namespace {
constexpr GUID profilerId = {0xa9d42c2f, 0xe128, 0x4762, {0x91,0xc0,0xd8,0xbd,0x36,0x9f,0xc6,0x4a}};
std::atomic<uint64_t> bytes{0}, errors{0};
thread_local uint64_t threadBytes = 0;

class Counter final : public Profiler {
public:
    HRESULT Initialize(IUnknown* runtime) override {
        HRESULT hr = runtime->QueryInterface(IID_ICorProfilerInfo15, reinterpret_cast<void**>(&pCorProfilerInfo));
        if (FAILED(hr)) return hr;
        return pCorProfilerInfo->SetEventMask(COR_PRF_ENABLE_OBJECT_ALLOCATED | COR_PRF_MONITOR_OBJECT_ALLOCATED);
    }

    HRESULT ObjectAllocated(ObjectID object, ClassID) override {
        SIZE_T size = 0;
        if (FAILED(pCorProfilerInfo->GetObjectSize2(object, &size)) || size == 0) {
            ++errors;
            return S_OK;
        }
        // Include the trailing pointer alignment used by both 64-bit targets.
        static_assert(sizeof(void*) == 8);
        size = (size + 7) & ~SIZE_T(7);
        threadBytes += size;
        bytes.fetch_add(size, std::memory_order_relaxed);
        return S_OK;
    }
};

// The class factory has process lifetime. The runtime owns each callback instance.
class Factory final : public IClassFactory {
public:
    ULONG AddRef() override { return 2; }
    ULONG Release() override { return 1; }
    HRESULT LockServer(BOOL) override { return S_OK; }
    HRESULT QueryInterface(REFIID iid, void** result) override {
        *result = nullptr;
        if (iid != IID_IUnknown && iid != IID_IClassFactory) return E_NOINTERFACE;
        *result = this;
        AddRef();
        return S_OK;
    }
    HRESULT CreateInstance(IUnknown* outer, REFIID iid, void** result) override {
        *result = nullptr;
        if (outer) return CLASS_E_NOAGGREGATION;
        auto* counter = new Counter();
        HRESULT hr = counter->QueryInterface(iid, result);
        if (FAILED(hr)) delete counter;
        return hr;
    }
};
}

extern "C" EXPORT HRESULT DllGetClassObject(REFCLSID clsid, REFIID iid, void** result) {
    static Factory factory;
    if (clsid != profilerId) return CLASS_E_CLASSNOTAVAILABLE;
    return factory.QueryInterface(iid, result);
}

extern "C" EXPORT uint64_t ProcessBytes() { return bytes.load(); }
extern "C" EXPORT uint64_t ThreadBytes() { return threadBytes; }
extern "C" EXPORT uint64_t Errors() { return errors.load(); }
