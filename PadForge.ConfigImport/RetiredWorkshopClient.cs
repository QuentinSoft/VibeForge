using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using PadForge.SteamWorkshop.Cache;
using PadForge.ConfigImport;

namespace PadForge.ConfigImport
{
    // Compatibility data for the already-hidden community browser and its
    // pure paging helpers. These are local view data, NOT Steam protocol
    // messages, and are never used to make or deserialize a network request.
    public enum WorkshopSort
    {
        RankedByVote, RankedByTrend, RankedByPublicationDate,
        RankedByTotalUniqueSubscriptions, RankedByVotesUp
    }

    public sealed class WorkshopSearchPage
    {
        public uint total { get; set; }
        public List<WorkshopSearchItem> publishedfiledetails { get; set; } = new();
    }

    public sealed class WorkshopSearchItem
    {
        public ulong publishedfileid { get; set; }
        public bool banned { get; set; }
        public string file_url { get; set; }
        public string title { get; set; }
        public ulong creator { get; set; }
        public ulong file_size { get; set; }
        public uint time_updated { get; set; }
        public ulong subscriptions { get; set; }
        public ulong lifetime_subscriptions { get; set; }
        public VoteData vote_data { get; set; }
        public List<Tag> tags { get; set; } = new();

        public sealed class VoteData
        {
            public uint votes_up { get; set; }
            public uint votes_down { get; set; }
        }

        public sealed class Tag
        {
            public string tag { get; set; }
            public string display_name { get; set; }
        }
    }
}

namespace PadForge.SteamWorkshop.Api
{
    /// <summary>
    /// Fail-closed compatibility surface for the retired community browser.
    /// No SteamKit2 reference, session, worker, socket, cache lookup or
    /// request. Even an enabled legacy gate cannot restore Workshop search.
    /// The original upstream client remains in its standalone legacy project.
    /// </summary>
    public sealed class SteamWorkshopClient : IAsyncDisposable
    {
        public const uint ControllerConfigsAppId = 241100;
        public const string RetiredMessage = "Online Steam Workshop search is not available in VibeForge.";

        public SteamWorkshopClient(ISteamWorkshopGate gate, SteamWorkshopCache cache = null)
            => SteamWorkshopGuard.EnsureEnabled(gate);

        public Task EnsureLoggedOnAsync(CancellationToken ct = default)
            => ct.IsCancellationRequested ? Task.FromCanceled(ct)
                : Task.FromException(new SteamWorkshopException(RetiredMessage));

        public Task<WorkshopSearchPage> SearchAsync(int appId,
            WorkshopSort queryType = WorkshopSort.RankedByTotalUniqueSubscriptions,
            int page = 1, int perPage = 30, IReadOnlyCollection<string> requiredTags = null,
            CancellationToken ct = default, string searchText = null)
            => ct.IsCancellationRequested ? Task.FromCanceled<WorkshopSearchPage>(ct)
                : Task.FromException<WorkshopSearchPage>(new SteamWorkshopException(RetiredMessage));

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
