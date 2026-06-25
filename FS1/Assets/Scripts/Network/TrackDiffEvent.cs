namespace FS1.Network
{
    // Internal client event. Not a generated network packet.
    // NetworkClientBase publishes this whenever an L2C response carries a TrackDiff
    // payload, regardless of the originating endpoint (facility buy / produced-item
    // collect / harvest-all / mail receive / cheat item). Stores subscribe via
    // eventBus.Subscribe<TrackDiffEvent> instead of subscribing to every packet type
    // that happens to carry a track delta. Symmetric to ItemDiffEvent.cs.
    //
    // Semantics: delta. The go server (and localbackend LocalTrackBackend) returns ONLY the
    // track rows that changed for this acquisition — the play-track keys that ticked
    // and the main quest whose accumulating Count advanced. PlayTracks are merged
    // key/value into TrackStore; MainQuest updates only the Count (quest identity and
    // State are NOT touched by a diff — those transition only through accept/reward).
    // Mirrors the server's genv.ToProtoTrackDiff output.
    //
    // The wrapped TrackDiff is the generated co.TrackDiff DTO (PlayTracks + MainQuest).
    // It is published as-is; the consuming Store (TrackStore.HandleTrackDiff) is the
    // single place that decides the merge semantics, online and localbackend alike.
    public sealed class TrackDiffEvent
    {
        public TrackDiff TrackDiff { get; }

        public TrackDiffEvent(TrackDiff trackDiff)
        {
            TrackDiff = trackDiff;
        }
    }
}
