using System.Globalization;
using System.Collections.ObjectModel;
using BuildingManagementSystem.Models;
using BuildingManagementSystem.Persistence;
using BuildingManagementSystem.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Avalonia.Styling;

namespace BuildingManagementSystem.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private readonly BuildingDatabase _database;
    private readonly AuthenticationService _authentication;

    public MainViewModel()
    {
        _database = new BuildingDatabase();
        _authentication = new AuthenticationService(_database);
        IsSetupMode = !_authentication.HasAdministrator;
        BuildingName = _database.GetSetting("BuildingName", "Building Management");
        RefreshData();
    }

    public ObservableCollection<Office> Offices { get; } = [];
    public ObservableCollection<Payment> Payments { get; } = [];
    public IReadOnlyList<string> FilterOptions { get; } = ["All offices", "Occupied", "Vacant", "Needs attention"];
    public IReadOnlyList<string> ThemeOptions { get; } = ["System", "Light", "Dark"];

    [ObservableProperty] private bool isSetupMode;
    [ObservableProperty] private bool isAuthenticated;
    [ObservableProperty] private string username = "";
    [ObservableProperty] private string password = "";
    [ObservableProperty] private string confirmPassword = "";
    [ObservableProperty] private string message = "";
    [ObservableProperty] private bool isError;
    [ObservableProperty] private string buildingName = "";
    [ObservableProperty] private string theme = "System";
    [ObservableProperty] private string searchText = "";
    [ObservableProperty] private string filter = "All offices";
    [ObservableProperty] private Office? selectedOffice;
    [ObservableProperty] private int? selectedOfficeId;
    [ObservableProperty] private string officeCode = "";
    [ObservableProperty] private string officeBlock = "";
    [ObservableProperty] private string officeFloor = "";
    [ObservableProperty] private string officeArea = "";
    [ObservableProperty] private string monthlyRent = "";
    [ObservableProperty] private bool vatEnabled;
    [ObservableProperty] private string vatRate = "0";
    [ObservableProperty] private string officeNotes = "";
    [ObservableProperty] private string tenantName = "";
    [ObservableProperty] private string tenantPhone = "";
    [ObservableProperty] private string tenantEmail = "";
    [ObservableProperty] private string tenantIdentityNumber = "";
    [ObservableProperty] private string agreementStartDate = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd");
    [ObservableProperty] private string agreementEndDate = DateOnly.FromDateTime(DateTime.Today.AddYears(1)).ToString("yyyy-MM-dd");
    [ObservableProperty] private string tenantNotes = "";
    [ObservableProperty] private string paymentAmount = "";
    [ObservableProperty] private string paymentDate = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd");
    [ObservableProperty] private string paymentPeriodMonths = "1";
    [ObservableProperty] private string paymentNotes = "";
    [ObservableProperty] private DashboardSummary dashboard = new(0, 0, 0, 0, 0, 0, 0, 0, 0);

    public string AuthHeading => IsSetupMode ? "Set up your administrator account" : "Welcome back";
    public string AuthDescription => IsSetupMode
        ? "Create the local administrator account to get started."
        : "Sign in to manage your building.";
    public string OfficeEditorHeading => SelectedOfficeId.HasValue ? "Edit office" : "Add an office";
    public string SelectedTenantSummary => SelectedOffice?.CurrentTenant is { } tenant
        ? $"{tenant.Name} · Agreement ends {tenant.AgreementEndDate:dd MMM yyyy}"
        : "No current tenant";
    public bool HasSelectedOffice => SelectedOffice is not null;
    public bool HasCurrentTenant => SelectedOffice?.CurrentTenant is not null;
    public bool ShowAuthentication => !IsAuthenticated;
    public bool ShowSignIn => !IsSetupMode && !IsAuthenticated;
    public bool ShowMessage => !string.IsNullOrWhiteSpace(Message);

    partial void OnIsSetupModeChanged(bool value)
    {
        OnPropertyChanged(nameof(AuthHeading));
        OnPropertyChanged(nameof(AuthDescription));
        OnPropertyChanged(nameof(ShowSignIn));
    }

    partial void OnSelectedOfficeChanged(Office? value)
    {
        SelectedOfficeId = value?.Id;
        OfficeCode = value?.Code ?? "";
        OfficeBlock = value?.Block ?? "";
        OfficeFloor = value?.Floor ?? "";
        OfficeArea = value?.Area.ToString(CultureInfo.CurrentCulture) ?? "";
        MonthlyRent = value?.MonthlyRent.ToString(CultureInfo.CurrentCulture) ?? "";
        VatEnabled = value?.VatEnabled ?? false;
        VatRate = value?.VatRate.ToString(CultureInfo.CurrentCulture) ?? "0";
        OfficeNotes = value?.Notes ?? "";
        TenantName = value?.CurrentTenant?.Name ?? "";
        TenantPhone = value?.CurrentTenant?.Phone ?? "";
        TenantEmail = value?.CurrentTenant?.Email ?? "";
        TenantIdentityNumber = value?.CurrentTenant?.IdentityNumber ?? "";
        AgreementStartDate = value?.CurrentTenant?.AgreementStartDate.ToString("yyyy-MM-dd")
            ?? DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd");
        AgreementEndDate = value?.CurrentTenant?.AgreementEndDate.ToString("yyyy-MM-dd")
            ?? DateOnly.FromDateTime(DateTime.Today.AddYears(1)).ToString("yyyy-MM-dd");
        TenantNotes = value?.CurrentTenant?.Notes ?? "";
        Payments.Clear();
        if (value is not null)
            foreach (var payment in _database.GetPayments(value.Id))
                Payments.Add(payment);
        OnPropertyChanged(nameof(OfficeEditorHeading));
        OnPropertyChanged(nameof(SelectedTenantSummary));
        OnPropertyChanged(nameof(HasSelectedOffice));
        OnPropertyChanged(nameof(HasCurrentTenant));
    }

    partial void OnIsAuthenticatedChanged(bool value) => OnPropertyChanged(nameof(ShowAuthentication));

    partial void OnMessageChanged(string value) => OnPropertyChanged(nameof(ShowMessage));

    partial void OnSearchTextChanged(string value) => RefreshData(value);
    partial void OnFilterChanged(string value) => RefreshData();
    partial void OnThemeChanged(string value)
    {
        if (Avalonia.Application.Current is { } app)
        {
            app.RequestedThemeVariant = value switch
            {
                "Light" => ThemeVariant.Light,
                "Dark" => ThemeVariant.Dark,
                _ => ThemeVariant.Default
            };
        }
        _database.SaveSetting("Theme", value);
    }

    [RelayCommand]
    private void CreateAdministrator()
    {
        try
        {
            if (Password != ConfirmPassword)
                throw new ArgumentException("The passwords do not match.");
            _authentication.CreateAdministrator(Username, Password);
            Password = "";
            ConfirmPassword = "";
            IsSetupMode = false;
            SetMessage("Administrator account created. Sign in to continue.");
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            SetMessage(exception.Message, true);
        }
    }

    [RelayCommand]
    private void SignIn()
    {
        if (!_authentication.SignIn(Username, Password))
        {
            SetMessage("The username or password is incorrect.", true);
            return;
        }
        IsAuthenticated = true;
        Password = "";
        Message = "";
        Theme = _database.GetSetting("Theme", "System");
        RefreshData();
    }

    [RelayCommand]
    private void SignOut()
    {
        IsAuthenticated = false;
        Password = "";
        Username = "";
        SelectedOffice = null;
        Message = "";
    }

    [RelayCommand]
    private void NewOffice()
    {
        SelectedOffice = null;
        OfficeCode = "";
        OfficeBlock = "";
        OfficeFloor = "";
        OfficeArea = "";
        MonthlyRent = "";
        VatEnabled = false;
        VatRate = "0";
        OfficeNotes = "";
    }

    [RelayCommand]
    private void SaveOffice()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(OfficeCode))
                throw new ArgumentException("Enter an office name or code.");
            if (!TryParseDecimal(OfficeArea, out var area) || area <= 0)
                throw new ArgumentException("Enter an area greater than zero.");
            if (!TryParseDecimal(MonthlyRent, out var rent) || rent < 0)
                throw new ArgumentException("Enter a valid monthly rent.");
            if (!TryParseDecimal(VatRate, out var rate) || rate < 0 || rate > 100)
                throw new ArgumentException("VAT rate must be between 0 and 100.");
            var id = _database.SaveOffice(SelectedOfficeId, OfficeCode.Trim(), OfficeBlock.Trim(),
                OfficeFloor.Trim(), area, rent, VatEnabled, rate, OfficeNotes.Trim());
            RefreshData();
            SelectedOffice = Offices.FirstOrDefault(o => o.Id == id);
            SetMessage("Office saved.");
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException
                                            or Microsoft.Data.Sqlite.SqliteException)
        {
            SetMessage(exception is Microsoft.Data.Sqlite.SqliteException
                ? "That office code is already in use, or the database could not save the office."
                : exception.Message, true);
        }
    }

    [RelayCommand]
    private void DeleteOffice()
    {
        if (SelectedOffice is null)
            return;
        try
        {
            var deletedId = SelectedOffice.Id;
            _database.DeleteOffice(deletedId);
            SelectedOffice = null;
            RefreshData();
            SetMessage("Office deleted. A backup has been saved on this computer.");
        }
        catch (Exception exception)
        {
            SetMessage($"Could not delete the office: {exception.Message}", true);
        }
    }

    [RelayCommand]
    private void SaveTenant()
    {
        try
        {
            if (SelectedOffice is null)
                throw new ArgumentException("Select an office first.");
            if (string.IsNullOrWhiteSpace(TenantName))
                throw new ArgumentException("Enter the tenant's name.");
            if (!DateOnly.TryParse(AgreementStartDate, out var start) ||
                !DateOnly.TryParse(AgreementEndDate, out var end) || end <= start)
                throw new ArgumentException("Enter valid agreement dates; the end date must be after the start date.");
            _database.SaveTenant(SelectedOffice.Id, TenantName.Trim(), TenantPhone.Trim(), TenantEmail.Trim(),
                TenantIdentityNumber.Trim(), start, end, TenantNotes.Trim());
            RefreshAndReselect(SelectedOffice.Id);
            SetMessage("Tenant and agreement saved.");
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException
                                            or Microsoft.Data.Sqlite.SqliteException)
        {
            SetMessage(exception is Microsoft.Data.Sqlite.SqliteException
                ? "Could not save this tenant. Confirm the office is available."
                : exception.Message, true);
        }
    }

    [RelayCommand]
    private void RemoveTenant()
    {
        if (SelectedOffice is null)
            return;
        try
        {
            var id = SelectedOffice.Id;
            _database.RemoveTenant(id);
            RefreshAndReselect(id);
            SetMessage("Tenant marked as removed; their payment history is retained.");
        }
        catch (Exception exception)
        {
            SetMessage($"Could not remove tenant: {exception.Message}", true);
        }
    }

    [RelayCommand]
    private void RecordPayment()
    {
        try
        {
            if (SelectedOffice is null)
                throw new ArgumentException("Select an office first.");
            if (!TryParseDecimal(PaymentAmount, out var amount) || amount <= 0)
                throw new ArgumentException("Enter a payment amount greater than zero.");
            if (!DateOnly.TryParse(PaymentDate, out var paidDate))
                throw new ArgumentException("Enter a valid payment date.");
            if (!int.TryParse(PaymentPeriodMonths, out var months) || months < 1 || months > 120)
                throw new ArgumentException("Payment period must be between 1 and 120 months.");
            var id = SelectedOffice.Id;
            _database.RecordPayment(id, amount, paidDate, months, PaymentNotes.Trim());
            PaymentAmount = "";
            PaymentNotes = "";
            RefreshAndReselect(id);
            SetMessage("Payment recorded and next due date updated.");
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            SetMessage(exception.Message, true);
        }
    }

    [RelayCommand]
    private void SaveBuildingSettings()
    {
        if (string.IsNullOrWhiteSpace(BuildingName))
        {
            SetMessage("Building name cannot be empty.", true);
            return;
        }
        _database.SaveSetting("BuildingName", BuildingName.Trim());
        SetMessage("Building settings saved.");
    }

    [RelayCommand]
    private void Refresh()
    {
        RefreshData();
        SetMessage("Dashboard updated.");
    }

    private void RefreshAndReselect(int id)
    {
        RefreshData();
        SelectedOffice = Offices.FirstOrDefault(o => o.Id == id);
    }

    private void RefreshData(string? search = null)
    {
        var offices = _database.GetOffices(search ?? SearchText);
        var filtered = Filter switch
        {
            "Occupied" => offices.Where(o => o.IsOccupied),
            "Vacant" => offices.Where(o => !o.IsOccupied),
            "Needs attention" => offices.Where(o => o.Status is "Agreement expired" or "Expires soon" or "Rent overdue"),
            _ => offices
        };
        var selectedId = SelectedOfficeId;
        Offices.Clear();
        foreach (var office in filtered)
            Offices.Add(office);
        if (selectedId.HasValue && Offices.FirstOrDefault(o => o.Id == selectedId) is { } refreshed)
            SelectedOffice = refreshed;
        else if (SelectedOffice is not null)
            SelectedOffice = null;
        Dashboard = _database.GetDashboard();
    }

    private void SetMessage(string text, bool error = false)
    {
        Message = text;
        IsError = error;
    }

    private static bool TryParseDecimal(string value, out decimal result) =>
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.CurrentCulture, out result)
        || decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out result);
}
