using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;

namespace MilsimPlanning.Api.Data;

/// <summary>
/// Planning's own database (BUILD-PLAN 1.1, option A). No Identity tables: accounts live in BLUFOR
/// Tracking, and Planning stores Tracking ids as plain values with no cross-database foreign keys.
/// </summary>
public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<EmailConfirmationCode> EmailConfirmationCodes => Set<EmailConfirmationCode>();
    public DbSet<FactionPlan> FactionPlans => Set<FactionPlan>();
    public DbSet<FactionStaff> FactionStaff => Set<FactionStaff>();
    public DbSet<Field> Fields => Set<Field>();
    public DbSet<FieldStaff> FieldStaff => Set<FieldStaff>();
    public DbSet<FieldEvent> FieldEvents => Set<FieldEvent>();
    public DbSet<StaffInvite> StaffInvites => Set<StaffInvite>();
    public DbSet<TakeoverRequest> TakeoverRequests => Set<TakeoverRequest>();
    public DbSet<PlanActivity> PlanActivities => Set<PlanActivity>();

    public DbSet<Platoon> Platoons => Set<Platoon>();
    public DbSet<Squad> Squads => Set<Squad>();
    public DbSet<EventPlayer> EventPlayers => Set<EventPlayer>();
    public DbSet<InfoSection> InfoSections => Set<InfoSection>();
    public DbSet<InfoSectionAttachment> InfoSectionAttachments => Set<InfoSectionAttachment>();
    public DbSet<BriefingVisit> BriefingVisits => Set<BriefingVisit>();
    public DbSet<MapResource> MapResources => Set<MapResource>();
    public DbSet<UploadSlot> UploadSlots => Set<UploadSlot>();
    public DbSet<NotificationBlast> NotificationBlasts => Set<NotificationBlast>();
    public DbSet<RosterChangeRequest> RosterChangeRequests => Set<RosterChangeRequest>();
    public DbSet<RadioNet> RadioNets => Set<RadioNet>();

    // The side's map (MP2, #1028), shaped like Tracking's tables.
    public DbSet<MapRoute> MapRoutes => Set<MapRoute>();
    public DbSet<MapRoutePoint> MapRoutePoints => Set<MapRoutePoint>();
    public DbSet<MapZone> MapZones => Set<MapZone>();
    public DbSet<MapStructure> MapStructures => Set<MapStructure>();
    public DbSet<MapStreetLabel> MapStreetLabels => Set<MapStreetLabel>();
    public DbSet<MapPoi> MapPois => Set<MapPoi>();
    public DbSet<MapTraceLayer> MapTraceLayers => Set<MapTraceLayer>();

    /// <summary>The sender's Tracking API token, sealed (#1049). Never plaintext.</summary>
    public DbSet<SenderToken> SenderTokens => Set<SenderToken>();

    /// <summary>The send of a side to Tracking, its parts and its log (#1051).</summary>
    public DbSet<SendJob> SendJobs => Set<SendJob>();
    public DbSet<SendStep> SendSteps => Set<SendStep>();
    public DbSet<SendLogEntry> SendLog => Set<SendLogEntry>();
    public DbSet<SendEmail> SendEmails => Set<SendEmail>();

    /// <summary>One row per MCP tool call (#984). Separate from the plan activity log: see McpToolCall.</summary>
    public DbSet<McpToolCall> McpToolCalls => Set<McpToolCall>();
    /// <summary>Previews waiting for a confirm call (#1016). Hashes only.</summary>
    public DbSet<McpConfirmation> McpConfirmations => Set<McpConfirmation>();
    /// <summary>One row per blast recipient (#975): who it was for, and what happened.</summary>
    public DbSet<EmailDelivery> EmailDeliveries => Set<EmailDelivery>();
    /// <summary>AI assistant tokens made in Settings (#1015). Hashes only.</summary>
    public DbSet<PersonalAccessToken> PersonalAccessTokens => Set<PersonalAccessToken>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        // ── Accounts ─────────────────────────────────────────────────────────
        builder.Entity<Account>(e =>
        {
            e.Property(a => a.Id).ValueGeneratedNever();
            e.Property(a => a.Email).HasMaxLength(320);
            e.Property(a => a.EmailConfirmedFor).HasMaxLength(320);
            e.Property(a => a.DisplayName).HasMaxLength(100);
            e.Ignore(a => a.IsEmailConfirmed);
            e.HasIndex(a => a.Email);
        });

        builder.Entity<EmailConfirmationCode>(e =>
        {
            e.Property(c => c.Email).HasMaxLength(320);
            e.Property(c => c.CodeHash).HasMaxLength(64);
            e.HasOne(c => c.Account).WithMany().HasForeignKey(c => c.AccountId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(c => new { c.AccountId, c.CreatedAt });
        });

        // ── Faction plan (root) ──────────────────────────────────────────────
        builder.Entity<FactionPlan>(e =>
        {
            e.Property(p => p.EventName).HasMaxLength(200);
            e.Property(p => p.TimeZone).HasMaxLength(64);
            e.Property(p => p.FieldName).HasMaxLength(200);
            e.Property(p => p.EventSiteUrl).HasMaxLength(500);
            e.Property(p => p.SideName).HasMaxLength(120);
            e.Property(p => p.ShortName).HasMaxLength(32);
            e.Property(p => p.SideColor).HasMaxLength(7);
            e.Property(p => p.OpforName).HasMaxLength(120);
            e.Property(p => p.OpforColor).HasMaxLength(7);
            e.Property(p => p.OpforLeaderEmail).HasMaxLength(320);
            e.Property(p => p.JoinSlug).HasMaxLength(80);
            e.Property(p => p.RadioRegion).HasMaxLength(8).HasDefaultValue("US");
            e.Property(p => p.MarshalChannel).HasMaxLength(16);

            /* THE SLUG IS GLOBALLY UNIQUE, because it is the whole address: /plan/join/<slug>
             * names one side and nothing else. Filtered, because most plans have no link yet. */
            e.HasIndex(p => p.JoinSlug)
                .IsUnique()
                .HasFilter("\"JoinSlug\" IS NOT NULL");
        });

        builder.Entity<FactionStaff>(e =>
        {
            e.HasIndex(s => new { s.FactionPlanId, s.AccountId }).IsUnique();
            // One owner per plan, enforced by the database.
            e.HasIndex(s => s.FactionPlanId).IsUnique().HasFilter("\"Role\" = 2").HasDatabaseName("IX_FactionStaff_OneOwner");
            e.HasIndex(s => s.AccountId);
            e.HasOne(s => s.FactionPlan).WithMany(p => p.Staff).HasForeignKey(s => s.FactionPlanId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(s => s.Account).WithMany().HasForeignKey(s => s.AccountId).OnDelete(DeleteBehavior.Restrict);
        });

        // ── The field (path B, #1087) ────────────────────────────────────────
        builder.Entity<Field>(e =>
        {
            e.Property(f => f.Name).HasMaxLength(200);
            e.Property(f => f.Location).HasMaxLength(200);
            e.Property(f => f.FpsLimits).HasMaxLength(300);
            e.Property(f => f.EyeProtection).HasMaxLength(300);
            e.Property(f => f.WaiverUrl).HasMaxLength(500);
        });

        builder.Entity<FieldStaff>(e =>
        {
            e.HasIndex(s => new { s.FieldId, s.AccountId }).IsUnique();
            // One owner per field, as IX_FactionStaff_OneOwner does for a plan.
            e.HasIndex(s => s.FieldId).IsUnique().HasFilter("\"Role\" = 2").HasDatabaseName("IX_FieldStaff_OneOwner");
            e.HasIndex(s => s.AccountId);
            e.HasOne(s => s.Field).WithMany(f => f.Staff).HasForeignKey(s => s.FieldId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(s => s.Account).WithMany().HasForeignKey(s => s.AccountId).OnDelete(DeleteBehavior.Restrict);
        });

        /* An event outlives its field: deleting a field leaves last year's plan in place, with no field. */
        builder.Entity<FactionPlan>()
            .HasOne<Field>().WithMany().HasForeignKey(p => p.FieldId).OnDelete(DeleteBehavior.SetNull);

        /* One year's event at the field (#1088). Both links SET NULL for the same reason as the line
         * above: deleting a field or an event row must never delete a side's plan. */
        builder.Entity<FieldEvent>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.TimeZone).HasMaxLength(64);
            e.HasIndex(x => x.FieldId);
            e.HasOne<Field>().WithMany().HasForeignKey(x => x.FieldId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<FieldEvent>().WithMany().HasForeignKey(x => x.CopiedFromId).OnDelete(DeleteBehavior.SetNull);
        });
        builder.Entity<FactionPlan>()
            .HasOne<FieldEvent>().WithMany().HasForeignKey(p => p.FieldEventId).OnDelete(DeleteBehavior.SetNull);

        builder.Entity<StaffInvite>(e =>
        {
            e.Property(i => i.Email).HasMaxLength(320);
            e.HasOne(i => i.FactionPlan).WithMany().HasForeignKey(i => i.FactionPlanId).OnDelete(DeleteBehavior.Cascade);

            /* Looked up BY HASH, so it is unique: two rows sharing one would make which invitation
             * you accept a matter of row order. */
            e.HasIndex(i => i.TokenHash).IsUnique();

            /* ONE OPEN INVITATION per address per side. Without this a leader who clicks twice
             * sends two links, and the second answer lands on a row nobody is looking at. */
            e.HasIndex(i => new { i.FactionPlanId, i.Email })
                .IsUnique()
                .HasFilter("\"AcceptedAt\" IS NULL AND \"DeclinedAt\" IS NULL AND \"RevokedAt\" IS NULL")
                .HasDatabaseName("IX_StaffInvites_OneOpenPerEmail");
        });

        builder.Entity<TakeoverRequest>(e =>
        {
            e.HasOne(t => t.FactionPlan).WithMany().HasForeignKey(t => t.FactionPlanId).OnDelete(DeleteBehavior.Cascade);

            /* ONE OPEN REQUEST per side. Two co-leaders both asking would race for the same side,
             * and whichever settled last would win by accident. */
            e.HasIndex(t => t.FactionPlanId)
                .IsUnique()
                .HasFilter("\"DeclinedAt\" IS NULL AND \"CompletedAt\" IS NULL AND \"WithdrawnAt\" IS NULL")
                .HasDatabaseName("IX_TakeoverRequests_OneOpenPerPlan");
        });

        // ── Upload slots (M0 review B2) ──────────────────────────────────────
        builder.Entity<UploadSlot>(e =>
        {
            e.Property(u => u.Id).ValueGeneratedNever();          // the server picks the upload id
            e.Property(u => u.FileName).HasMaxLength(120);
            e.Property(u => u.ContentType).HasMaxLength(255);
            e.HasOne(u => u.FactionPlan).WithMany().HasForeignKey(u => u.FactionPlanId).OnDelete(DeleteBehavior.Cascade);

            // Quotas are summed per plan and per account on every upload, and the sweeper looks for old
            // unused slots, so those are the three reads worth indexing.
            e.HasIndex(u => new { u.FactionPlanId, u.UsedAt });
            e.HasIndex(u => new { u.IssuedToAccountId, u.UsedAt });
            e.HasIndex(u => u.IssuedAt);
        });

        builder.Entity<McpToolCall>(e =>
        {
            // The two questions this table gets asked: what has this account's assistant been doing,
            // and what has happened on this plan. Both are "most recent first".
            e.HasIndex(c => new { c.AccountId, c.At });
            e.HasIndex(c => new { c.FactionPlanId, c.At });
            e.Property(c => c.Tool).HasMaxLength(100);
            e.Property(c => c.Via).HasMaxLength(200);
        });

        builder.Entity<McpConfirmation>(e =>
        {
            e.Property(c => c.TokenHash).HasMaxLength(64);
            e.Property(c => c.Tool).HasMaxLength(100);
            e.Property(c => c.ArgumentsHash).HasMaxLength(64);
            e.Property(c => c.PlanStamp).HasMaxLength(64);
            e.HasIndex(c => c.TokenHash).IsUnique();
        });

        builder.Entity<PersonalAccessToken>(e =>
        {
            e.Property(t => t.Name).HasMaxLength(60);
            e.Property(t => t.Scope).HasMaxLength(5);
            e.Property(t => t.TokenHash).HasMaxLength(64);
            e.Property(t => t.Hint).HasMaxLength(8);
            // Every MCP request looks a token up by its hash, so this is the index that matters.
            e.HasIndex(t => t.TokenHash).IsUnique();
            e.HasIndex(t => t.AccountId);
            e.HasOne(t => t.Account).WithMany().HasForeignKey(t => t.AccountId).OnDelete(DeleteBehavior.Cascade);
        });

        // The sender's Tracking token (#1049). One live token for each sender on each plan, enforced here.
        builder.Entity<SenderToken>(e =>
        {
            e.Property(t => t.Name).HasMaxLength(100);
            e.Property(t => t.Hint).HasMaxLength(16);
            e.Property(t => t.Cipher).HasMaxLength(2000);
            e.Property(t => t.RevokeReason).HasMaxLength(32);
            e.HasIndex(t => new { t.FactionPlanId, t.AccountId }).IsUnique().HasFilter("\"RevokedAt\" IS NULL");
            // The revoke at sign-in looks a sender's rows up by account.
            e.HasIndex(t => t.AccountId);
            e.HasOne(t => t.FactionPlan).WithMany().HasForeignKey(t => t.FactionPlanId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(t => t.Account).WithMany().HasForeignKey(t => t.AccountId).OnDelete(DeleteBehavior.Cascade);
        });

        // The send job (#1051). The filtered unique index IS the sender lock: one live job for each plan.
        builder.Entity<SendJob>(e =>
        {
            e.Property(j => j.Error).HasMaxLength(500);
            e.Property(j => j.KnownGamesJson).HasMaxLength(8000);
            e.Property(j => j.HoldReason).HasMaxLength(500);
            e.Property(j => j.HoldRow).HasMaxLength(24);
            e.Property(j => j.SentSnapshotJson).HasColumnType("text");
            e.Property(j => j.Kind).HasMaxLength(12).HasDefaultValue(SendJobKinds.Send);
            e.Property(j => j.UpdateJson).HasColumnType("text");
            e.HasIndex(j => j.FactionPlanId).IsUnique().HasFilter("\"State\" <> 3");
            e.HasIndex(j => new { j.FactionPlanId, j.CreatedAt });
            e.HasOne(j => j.FactionPlan).WithMany().HasForeignKey(j => j.FactionPlanId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(j => j.Steps).WithOne(x => x.SendJob).HasForeignKey(x => x.SendJobId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(j => j.Log).WithOne(x => x.SendJob).HasForeignKey(x => x.SendJobId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<SendStep>(e =>
        {
            e.Property(x => x.Key).HasMaxLength(24);
            e.Property(x => x.Detail).HasMaxLength(500);
            e.Property(x => x.Error).HasMaxLength(500);
            e.HasIndex(x => new { x.SendJobId, x.Key }).IsUnique();
        });
        builder.Entity<SendEmail>(e =>
        {
            e.Property(x => x.LastError).HasMaxLength(300);
            e.HasIndex(x => new { x.FactionPlanId, x.EventPlayerId }).IsUnique();   // one row for each player: a resend updates it
            e.HasOne<FactionPlan>().WithMany().HasForeignKey(x => x.FactionPlanId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<EventPlayer>().WithMany().HasForeignKey(x => x.EventPlayerId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<SendJob>().WithMany().HasForeignKey(x => x.SendJobId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<SendLogEntry>(e =>
        {
            e.Property(x => x.Text).HasMaxLength(300);
            e.HasIndex(x => new { x.SendJobId, x.At });
        });

        builder.Entity<EmailDelivery>(e =>
        {
            // "what happened to this blast" and "did this address ever get anything".
            e.HasIndex(d => new { d.NotificationBlastId, d.Status });
            e.HasIndex(d => d.ToAddress);
            e.Property(d => d.ToAddress).HasMaxLength(320);
            e.Property(d => d.Error).HasMaxLength(500);
            e.HasOne(d => d.NotificationBlast).WithMany()
                .HasForeignKey(d => d.NotificationBlastId).OnDelete(DeleteBehavior.Cascade);
        });


        builder.Entity<PlanActivity>(e =>
        {
            e.Property(a => a.Action).HasMaxLength(64);
            e.Property(a => a.Via).HasMaxLength(160);
            e.Property(a => a.Detail).HasMaxLength(1000);
            e.HasIndex(a => new { a.FactionPlanId, a.At });
            e.HasOne(a => a.FactionPlan).WithMany().HasForeignKey(a => a.FactionPlanId).OnDelete(DeleteBehavior.Cascade);
        });

        // ── Units and roster ─────────────────────────────────────────────────
        builder.Entity<Platoon>(e =>
        {
            e.HasOne(p => p.FactionPlan).WithMany(f => f.Platoons).HasForeignKey(p => p.FactionPlanId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(p => new { p.FactionPlanId, p.Order });
        });

        builder.Entity<Squad>(e => e.HasIndex(s => new { s.PlatoonId, s.Order }));

        builder.Entity<EventPlayer>(e =>
        {
            /* Still unique per plan, and still correct with a nullable email: Postgres allows
             * repeated NULLs in a unique index, so many unclaimed places sit on one plan while two
             * identical addresses still collide (#1000). */
            e.HasIndex(ep => new { ep.FactionPlanId, ep.Email }).IsUnique();

            /* THE CLAIM TOKEN HASH IS UNIQUE, and that is a correctness rule, not tidiness: a claim
             * looks a place up BY HASH, so two rows sharing one would make which place you claim a
             * matter of row order. Filtered, because every real player has no token. */
            e.Property(ep => ep.ImportSource).HasMaxLength(64);
            e.Property(ep => ep.PlayWith).HasMaxLength(200);
            e.Property(ep => ep.EmergencyContact).HasMaxLength(200);

            e.HasIndex(ep => ep.ClaimTokenHash)
                .IsUnique()
                .HasFilter("\"ClaimTokenHash\" IS NOT NULL");
            e.HasIndex(ep => ep.AccountId);
            e.HasOne(ep => ep.FactionPlan).WithMany(f => f.Players).HasForeignKey(ep => ep.FactionPlanId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(ep => ep.Platoon).WithMany(p => p.Players).HasForeignKey(ep => ep.PlatoonId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(ep => ep.Squad).WithMany(s => s.Players).HasForeignKey(ep => ep.SquadId).OnDelete(DeleteBehavior.SetNull);
        });

        // ── Briefing, maps, announcements ────────────────────────────────────
        builder.Entity<InfoSection>(e =>
        {
            e.HasOne(s => s.FactionPlan).WithMany(f => f.InfoSections).HasForeignKey(s => s.FactionPlanId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(s => new { s.FactionPlanId, s.Order });
        });

        builder.Entity<BriefingVisit>(e =>
        {
            e.HasKey(v => new { v.AccountId, v.FactionPlanId });
            e.HasOne(v => v.FactionPlan).WithMany().HasForeignKey(v => v.FactionPlanId).OnDelete(DeleteBehavior.Cascade);
            // Deleting the account takes its visits with it (S01).
            e.HasOne<Account>().WithMany().HasForeignKey(v => v.AccountId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<MapResource>(e =>
        {
            e.HasOne(r => r.FactionPlan).WithMany(f => f.MapResources).HasForeignKey(r => r.FactionPlanId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(r => new { r.FactionPlanId, r.Order });
        });

        // ── The side's map (#1028) ───────────────────────────────────────────
        builder.Entity<FactionPlan>(e =>
        {
            e.Property(p => p.GridLineColor).HasMaxLength(8).HasDefaultValue("white");
            e.Property(p => p.MapMinZoom).HasDefaultValue(13);
            e.Property(p => p.MapMaxZoom).HasDefaultValue(16);
            e.Property(p => p.TileTestError).HasMaxLength(300);
        });
        builder.Entity<MapRoute>(e =>
        {
            e.Property(r => r.Label).HasMaxLength(120);
            e.HasIndex(r => new { r.FactionPlanId, r.WireId }).IsUnique();
            e.HasMany(r => r.Points).WithOne().HasForeignKey(p => p.RouteId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<FactionPlan>().WithMany().HasForeignKey(r => r.FactionPlanId).OnDelete(DeleteBehavior.Cascade);
        });
        // The PDF trace layer (#1029): one per side, Planning only. Its files go with the plan.
        builder.Entity<MapTraceLayer>(e =>
        {
            e.Property(t => t.FileName).HasMaxLength(120);
            e.Property(t => t.ContentType).HasMaxLength(64);
            e.Property(t => t.Error).HasMaxLength(500);
            e.HasIndex(t => t.FactionPlanId).IsUnique();
            e.HasOne<FactionPlan>().WithMany().HasForeignKey(t => t.FactionPlanId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<MapZone>(e =>
        {
            e.Property(z => z.Label).HasMaxLength(120);
            e.HasIndex(z => z.FactionPlanId);
            e.HasOne<FactionPlan>().WithMany().HasForeignKey(z => z.FactionPlanId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<MapStructure>(e =>
        {
            e.Property(x => x.Label).HasMaxLength(120);
            e.HasIndex(x => x.FactionPlanId);
            e.HasOne<FactionPlan>().WithMany().HasForeignKey(x => x.FactionPlanId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<MapStreetLabel>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(120);
            e.HasIndex(x => x.FactionPlanId);
            e.HasOne<FactionPlan>().WithMany().HasForeignKey(x => x.FactionPlanId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<MapPoi>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(120);
            e.HasIndex(x => new { x.FactionPlanId, x.WireId }).IsUnique();
            e.HasOne<FactionPlan>().WithMany().HasForeignKey(x => x.FactionPlanId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<RadioNet>(e =>
        {
            e.Property(n => n.Name).HasMaxLength(32);
            e.Property(n => n.PrimaryChannel).HasMaxLength(16);
            e.Property(n => n.AlternateChannel).HasMaxLength(16);
            e.HasIndex(n => new { n.FactionPlanId, n.Order });
            e.HasOne(n => n.FactionPlan).WithMany(p => p.RadioNets).HasForeignKey(n => n.FactionPlanId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<NotificationBlast>(e =>
        {
            e.HasOne(b => b.FactionPlan).WithMany(f => f.NotificationBlasts).HasForeignKey(b => b.FactionPlanId).OnDelete(DeleteBehavior.Cascade);
            e.Property(b => b.Audience).HasMaxLength(20).HasDefaultValue("everyone");
        });

        // ── Change requests ──────────────────────────────────────────────────
        builder.Entity<RosterChangeRequest>(e =>
        {
            e.HasOne(r => r.EventPlayer).WithMany().HasForeignKey(r => r.EventPlayerId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(r => r.FactionPlan).WithMany().HasForeignKey(r => r.FactionPlanId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(r => new { r.EventPlayerId, r.Status });
            e.HasIndex(r => new { r.FactionPlanId, r.Status });
            e.Property(r => r.Kind).HasMaxLength(16).HasDefaultValue("other");
        });
    }
}
