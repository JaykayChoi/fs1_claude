namespace FS1.Network.Clients
{
    // Narrow read-only view of GameConfig consumed by pushd / chat code.
    // ProjectLifetimeScope reads EnablePushd at container build to decide
    // whether to register PushClient at all; PushClient itself reads
    // MaxChatMessageLength for client-side length rejection before the
    // /chat/msg HTTP call.
    //
    // See GameConfig.cs for the global "no public fields, only narrow
    // interfaces" rule.
    public interface IPushdConfig
    {
        // pushd long-polling enabled. When false, PushClient is not
        // registered in the container at all — chat-related code paths
        // short-circuit on null IPushClient. Independent from server-side
        // lobbyd's gconf.IsPushdEnabled — both must be true for chat.
        bool EnablePushd { get; }

        // Max chat message length enforced client-side before the HTTP call.
        // Server side enforces cms.FChatCategoryRow.TextLimit (+ margin) as
        // the source of truth; this value is a conservative client guard so
        // we don't waste a round-trip on definitely-too-long input.
        int MaxChatMessageLength { get; }
    }
}
