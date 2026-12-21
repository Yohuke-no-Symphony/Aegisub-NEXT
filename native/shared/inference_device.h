#pragma once

#ifdef _WIN32
#include <windows.h>
#include <dxcore.h>
#include <wrl/client.h>
#include <cstdint>
#include <vector>

namespace aegi::inference
{
    class npu_execution_probe
    {
        struct measurement
        {
            Microsoft::WRL::ComPtr<IDXCoreAdapter1> adapter;
            DXCoreEngineQueryInput input;
            uint64_t before;
        };

        HMODULE library = nullptr;
        std::vector<measurement> samples;

        static bool read(IDXCoreAdapter* adapter, const DXCoreEngineQueryInput& input, uint64_t& value)
        {
            DXCoreEngineQueryOutput output{};
            if (FAILED(adapter->QueryState(DXCoreAdapterState::AdapterEngineRunningTimeByProcessMicroseconds,
                        &input, &output)) || !output.processQuerySucceeded)
            {
                return false;
            }
            value = output.runningTime;
            return true;
        }

    public:
        explicit npu_execution_probe(uint32_t vendor_id)
        {
            library = LoadLibraryExW(L"dxcore.dll", nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
            if (!library)
            {
                return;
            }
            using create_t = HRESULT(WINAPI*)(REFIID, void**);
            const auto create = reinterpret_cast<create_t>(GetProcAddress(library, "DXCoreCreateAdapterFactory"));
            Microsoft::WRL::ComPtr<IDXCoreAdapterFactory> factory;
            Microsoft::WRL::ComPtr<IDXCoreAdapterList> list;
            constexpr GUID npu = {0xd46140c4, 0xadd7, 0x451b, {0x9e, 0x56, 0x06, 0xfe, 0x8c, 0x3b, 0x58, 0xed}};
            if (!create || FAILED(create(IID_PPV_ARGS(&factory))) || FAILED(factory->CreateAdapterList(1, &npu, list.GetAddressOf())))
            {
                return;
            }
            for (uint32_t i = 0; i < list->GetAdapterCount(); ++i)
            {
                Microsoft::WRL::ComPtr<IDXCoreAdapter1> adapter;
                DXCoreHardwareID id{};
                uint32_t physical_adapter = 0;
                uint32_t count = 0;
                bool hardware = false;
                if (FAILED(list->GetAdapter(i, adapter.GetAddressOf())) ||
                    FAILED(adapter->GetProperty(DXCoreAdapterProperty::IsHardware, &hardware)) || !hardware ||
                    FAILED(adapter->GetProperty(DXCoreAdapterProperty::HardwareID, &id)) || (id.vendorID != vendor_id &&
                        !(vendor_id == 0x1002 && id.vendorID == 0x1022)) ||
                    FAILED(adapter->GetPropertyWithInput(DXCoreAdapterProperty::AdapterEngineCount, &physical_adapter, &count)))
                {
                    continue;
                }
                for (uint32_t engine = 0; engine < count; ++engine)
                {
                    const DXCoreEngineQueryInput input{{0, engine}, GetCurrentProcessId()};
                    uint64_t time = 0;
                    if (read(adapter.Get(), input, time))
                    {
                        samples.push_back({adapter, input, time});
                    }
                }
            }
        }

        npu_execution_probe(const npu_execution_probe&) = delete;
        npu_execution_probe& operator=(const npu_execution_probe&) = delete;

        ~npu_execution_probe()
        {
            samples.clear();
            if (library)
            {
                FreeLibrary(library);
            }
        }

        bool available() const { return !samples.empty(); }

        bool verified() const
        {
            for (const auto& sample : samples)
            {
                uint64_t time = 0;
                if (read(sample.adapter.Get(), sample.input, time) && time > sample.before)
                {
                    return true;
                }
            }
            return false;
        }
    };
}
#endif
