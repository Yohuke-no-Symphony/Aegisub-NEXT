#pragma once
#include "core_audio_clock_observation.h"
#include <chrono>
#include <cstdint>
#include <optional>

class CoreAudioClockContinuity
{
public:
    using Clock = std::chrono::steady_clock;

    CoreAudioClockContinuity(int buffer_frames, int sample_rate)
        : buffer_frames(buffer_frames), buffer_duration(1'000'000'000LL * buffer_frames / sample_rate)
    {
    }

    CoreAudioClockObservation observe(int64_t sample_frame, bool route_matches, Clock::time_point now)
    {
        if (!route_matches)
        {
            return CoreAudioClockObservation::INVALID;
        }
        if (awaiting_start && sample_frame <= last_frame)
        {
            return now < startup_deadline ? CoreAudioClockObservation::WAITING : CoreAudioClockObservation::INVALID;
        }
        if (sample_frame < last_frame || (regression_deadline && sample_frame == last_frame))
        {
            if (sample_frame < last_frame - buffer_frames)
            {
                return CoreAudioClockObservation::INVALID;
            }
            if (!regression_deadline)
            {
                regression_deadline = now + buffer_duration;
            }
            return now < *regression_deadline ? CoreAudioClockObservation::WAITING : CoreAudioClockObservation::INVALID;
        }
        regression_deadline.reset();
        last_frame = sample_frame;
        awaiting_start = false;
        return CoreAudioClockObservation::ACCEPTED;
    }

    bool can_wait_for_timestamp(bool queue_not_running, bool paused, Clock::time_point now) const
    {
        return queue_not_running && (paused || (awaiting_start && now < startup_deadline));
    }

    void begin_run(Clock::time_point now)
    {
        awaiting_start = true;
        startup_deadline = now + std::chrono::seconds(1);
        regression_deadline.reset();
    }

    void reset()
    {
        last_frame = 0;
        awaiting_start = true;
        startup_deadline = {};
        regression_deadline.reset();
    }

private:
    const int buffer_frames;
    const std::chrono::nanoseconds buffer_duration;
    Clock::time_point startup_deadline{};
    std::optional<Clock::time_point> regression_deadline;
    bool awaiting_start = true;
    int64_t last_frame = 0;
};
