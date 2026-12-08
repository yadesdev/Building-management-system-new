namespace BuildingManagementSystem.Models;

public sealed record Office(
    int Id,
    string Code,
    string Block,
    string Floor,
    decimal Area,
    decimal MonthlyRent,
    bool VatEnabled,
    decimal VatRate,
    string Notes,
    Tenant? CurrentTenant,
    decimal VatAmount)
{
    public bool IsOccupied => CurrentTenant is not null;
    public decimal RentIncludingVat => MonthlyRent + VatAmount;
    public decimal ContractValue => CurrentTenant is null
        ? 0
        : MonthlyRent * CurrentTenant.AgreementDurationMonths;
    public string Status => !IsOccupied ? "Vacant" :
        CurrentTenant!.AgreementEndDate < DateOnly.FromDateTime(DateTime.Today) ? "Agreement expired" :
        CurrentTenant.AgreementEndDate <= DateOnly.FromDateTime(DateTime.Today.AddDays(30)) ? "Expires soon" :
        CurrentTenant.NextDueDate < DateOnly.FromDateTime(DateTime.Today) ? "Rent overdue" : "Occupied";
}

public sealed record Tenant(
    int Id,
    int OfficeId,
    string Name,
    string Phone,
    string Email,
    string IdentityNumber,
    DateOnly AgreementStartDate,
    DateOnly AgreementEndDate,
    int AgreementDurationMonths,
    DateOnly? LastPaidDate,
    DateOnly? NextDueDate,
    string Notes);

public sealed record Payment(
    int Id,
    decimal Amount,
    DateOnly PaidDate,
    int PeriodMonths,
    string Notes);

public sealed record DashboardSummary(
    int TotalOffices,
    int OccupiedOffices,
    int VacantOffices,
    decimal OccupancyRate,
    decimal MonthlyRent,
    decimal MonthlyVat,
    decimal ContractValue,
    decimal PaymentsCollected,
    int AttentionCount);
