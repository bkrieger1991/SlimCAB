using SlimCAB.Application.Features.CabMeeting;

namespace SlimCAB.Infrastructure.Realtime;

/// <summary>
/// Thread-safe in-memory broadcaster synchronizing active CAB meeting state across circuits.
/// </summary>
public sealed class InMemoryMeetingSyncService : IMeetingSyncService
{
    public event Action<MeetingSyncEvent>? OnMeetingChanged;

    public void Publish(MeetingSyncEvent syncEvent)
    {
        OnMeetingChanged?.Invoke(syncEvent);
    }
}
