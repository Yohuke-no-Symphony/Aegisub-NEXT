#pragma once

#include "frame_owner.h"
#include "source_alpha_compositor.h"

extern "C"
{
#include <libswscale/swscale.h>
}

namespace aeginext::decode
{
class PreviewConverter final
{
public:
    PreviewConverter();
    explicit PreviewConverter(int threadBudget);
    ~PreviewConverter();
    PreviewConverter(const PreviewConverter &) = delete;
    PreviewConverter &operator=(const PreviewConverter &) = delete;
    void Convert(const FrameOwner &owner, const an_preview_request &request,
        uint8_t *destination, uint64_t capacity);
    static an_preview_backend_info BackendInfo();
    int ThreadBudget() const noexcept { return cms_->threads; }

private:
    const AVFrame *TryResizePlaybackSource(const AVFrame *source, const an_preview_request &request);
    SwsContext *cms_ = nullptr;
    SwsContext *resampler_ = nullptr;
    SwsContext *playbackResampler_ = nullptr;
    FramePointer playbackSource_;
    FramePointer converted_;
    FramePointer output_;
    aeginext::media::SourceAlphaCompositor sourceAlpha_;
};
}
