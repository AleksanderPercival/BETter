using BETter.Domain.Enums;

namespace BETter.Domain.Services;

public sealed record EventSettlementSummary(
    Guid SportEventId,
    EventStatus EventStatus,
    int SettledSelectionsCount,
    int ProcessedSlipsCount,
    int WonSlipsCount,
    int LostSlipsCount,
    int VoidSlipsCount,
    int RemainingOpenSlipsCount);
