using System;
using System.Collections.Generic;
using FS1.Network;

namespace FS1.Models
{
    public interface IMailStore
    {
        IReadOnlyList<Mail> Mails { get; }

        // Count of mails with State == EMailState.Unread.
        int UnreadCount { get; }

        // True when at least one mail is unread. Convenience for badge display.
        bool HasUnread { get; }

        // Fired once per mutation (status replace, read, receive, receiveAll,
        // delete). ViewModels subscribe here instead of listening on individual
        // L2C packet types.
        event Action MailsChanged;
    }
}
