using System;
using System.Collections.Generic;
using FS1.Cms;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Clients;
using FS1.Network.L2C;
using FS1.Backend;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace FS1.Models
{
    // Mirrors server mail state. Subscribes to 5 L2C mail events via
    // NetworkEventBus. On mutation responses (Read/Receive/ReceiveAll/Delete)
    // the Store re-fetches the full status because those L2C packets carry
    // no mail-ID payload -- only an ACK or attached-item list.
    public sealed class MailStore : IMailStore, IDisposable
    {
        private readonly NetworkEventBus eventBus;
        private readonly ILobbyClient lobby;
        private readonly IMailBackend mailBackend;

        private List<Mail> mails = new();

        public IReadOnlyList<Mail> Mails => mails;

        public int UnreadCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < mails.Count; i++)
                {
                    if (mails[i].State == EMailState.Unread)
                    {
                        count++;
                    }
                }
                return count;
            }
        }

        public bool HasUnread => UnreadCount > 0;

        public event Action MailsChanged;

        public MailStore(NetworkEventBus eventBus, ILobbyClient lobby, IMailBackend mailBackend)
        {
            this.eventBus = eventBus;
            this.lobby = lobby;
            this.mailBackend = mailBackend;

            eventBus.Subscribe<MailStatus>(HandleMailStatus);
            eventBus.Subscribe<MailRead>(HandleMailRead);
            eventBus.Subscribe<MailReceive>(HandleMailReceive);
            eventBus.Subscribe<MailReceiveAll>(HandleMailReceiveAll);
            eventBus.Subscribe<MailDelete>(HandleMailDelete);

            // Subscribe to pushd game events so NewMail notifications
            // trigger a status re-fetch (live mailbox refresh).
            eventBus.Subscribe<PushdEvent>(HandlePushdEvent);

            lobby.OnSessionExpired += HandleSessionExpired;
        }

        public void Dispose()
        {
            eventBus.Unsubscribe<MailStatus>(HandleMailStatus);
            eventBus.Unsubscribe<MailRead>(HandleMailRead);
            eventBus.Unsubscribe<MailReceive>(HandleMailReceive);
            eventBus.Unsubscribe<MailReceiveAll>(HandleMailReceiveAll);
            eventBus.Unsubscribe<MailDelete>(HandleMailDelete);
            eventBus.Unsubscribe<PushdEvent>(HandlePushdEvent);

            lobby.OnSessionExpired -= HandleSessionExpired;
        }

        // MailStatus: full snapshot from server. Replace the whole list and
        // sort by CreatedUnixSec descending (newest first).
        private void HandleMailStatus(MailStatus data)
        {
            mails = data.Mails != null ? new List<Mail>(data.Mails) : new List<Mail>();
            SortByCreatedDesc();
            Debug.Log($"[MailStore] Mails loaded: {mails.Count}");
            MailsChanged?.Invoke();
        }

        // MailRead: server ACK (no payload). Re-fetch the full status so
        // local state reflects the server's post-mutation snapshot.
        private void HandleMailRead(MailRead data)
        {
            Debug.Log("[MailStore] MailRead ACK, re-fetching status");
            mailBackend.RefreshStatusAsync().Forget();
        }

        // MailReceive: server returns attached items (forwarded to ItemStore
        // via its own subscription). Re-fetch mail status for updated state.
        private void HandleMailReceive(MailReceive data)
        {
            Debug.Log("[MailStore] MailReceive ACK, re-fetching status");
            mailBackend.RefreshStatusAsync().Forget();
        }

        // MailReceiveAll: same pattern as MailReceive.
        private void HandleMailReceiveAll(MailReceiveAll data)
        {
            Debug.Log("[MailStore] MailReceiveAll ACK, re-fetching status");
            mailBackend.RefreshStatusAsync().Forget();
        }

        // MailDelete: server ACK (no payload). Re-fetch for updated list.
        private void HandleMailDelete(MailDelete data)
        {
            Debug.Log("[MailStore] MailDelete ACK, re-fetching status");
            mailBackend.RefreshStatusAsync().Forget();
        }

        private void SortByCreatedDesc()
        {
            mails.Sort((a, b) => b.CreatedUnixSec.CompareTo(a.CreatedUnixSec));
        }

        // Pushd game event: when server notifies NewMail, re-fetch the
        // full mail list so newly arrived mails appear without manual refresh.
        private void HandlePushdEvent(PushdEvent ev)
        {
            if (ev.Category == EPushdCategory.Game
                && ev.Type == (short)EGameEventType.NewMail)
            {
                Debug.Log("[MailStore] NewMail push received, re-fetching status");
                mailBackend.RefreshStatusAsync().Forget();
            }
        }

        private void HandleSessionExpired()
        {
            mails = new List<Mail>();
            Debug.Log("[MailStore] Session expired, data cleared");
            MailsChanged?.Invoke();
        }
    }
}
