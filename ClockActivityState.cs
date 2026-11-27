using System;

namespace GlassIsland
{
    enum ClockActivityKind { Timer, Stopwatch }
    enum ClockControlAction { Start, Pause, Stop }

    sealed class ClockActivity
    {
        public ClockActivity(ClockActivityKind kind, TimeSpan value, bool isRunning)
        {
            Kind = kind;
            ValueAtSample = value;
            IsRunning = isRunning;
            SampledAtUtc = DateTimeOffset.UtcNow;
        }

        public ClockActivityKind Kind { get; }
        public TimeSpan ValueAtSample { get; }
        public bool IsRunning { get; }
        public DateTimeOffset SampledAtUtc { get; }

        public TimeSpan CurrentValue
        {
            get
            {
                if (!IsRunning)
                    return ValueAtSample;

                TimeSpan elapsed = DateTimeOffset.UtcNow - SampledAtUtc;
                TimeSpan current = Kind == ClockActivityKind.Timer
                    ? ValueAtSample - elapsed
                    : ValueAtSample + elapsed;
                return current < TimeSpan.Zero ? TimeSpan.Zero : current;
            }
        }
    }

    sealed class ClockAlarm
    {
        public ClockAlarm(string name, DateTimeOffset nextOccurrence)
        {
            Name = name;
            NextOccurrence = nextOccurrence;
        }

        public string Name { get; }
        public DateTimeOffset NextOccurrence { get; }
    }

    sealed class ClockPollResult
    {
        public ClockActivity Activity { get; set; }
        public bool ClockWindowAvailable { get; set; }
        public bool ClockViewReadable { get; set; }
        public bool AlarmViewVisible { get; set; }
        public ClockAlarm NextAlarm { get; set; }
    }

    sealed class ClockActivityState
    {
        const int StaleActivitySeconds = 10;
        DateTimeOffset _lastActivitySeenUtc;

        public ClockActivity Activity { get; private set; }
        public ClockAlarm NextAlarm { get; private set; }

        public void ClearActivity() => Activity = null;

        public bool Apply(ClockPollResult poll, bool clearMissingActivity, DateTimeOffset now)
        {
            bool changed = false;
            if (poll?.Activity != null)
            {
                changed = Activity == null ||
                          Activity.Kind != poll.Activity.Kind ||
                          Activity.IsRunning != poll.Activity.IsRunning;
                Activity = poll.Activity;
                _lastActivitySeenUtc = now;
            }
            else if (clearMissingActivity || (poll != null && !poll.ClockWindowAvailable))
            {
                changed = Activity != null;
                Activity = null;
            }
            else if (poll?.ClockViewReadable == true &&
                     Activity != null &&
                     now - _lastActivitySeenUtc >= TimeSpan.FromSeconds(StaleActivitySeconds))
            {
                Activity = null;
                changed = true;
            }

            if (poll?.AlarmViewVisible == true)
                NextAlarm = poll.NextAlarm;
            else if (poll != null && !poll.ClockWindowAvailable)
                NextAlarm = null;

            return changed;
        }
    }
}
