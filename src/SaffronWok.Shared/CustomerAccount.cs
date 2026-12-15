namespace SaffronWok.Shared;

public sealed record RegisterCustomer(string FullName, string Password, string VerificationReceipt, string? Email = null);
public sealed record SignInCustomer(string PhoneNumber, string Password);
public sealed record CustomerProfile(Guid Id, string FullName, string PhoneNumber);
public sealed record CustomerSession(string Token, CustomerProfile Profile);

public sealed record UpdateCustomerName(string FullName);
public sealed record ChangeCustomerPassword(string CurrentPassword, string NewPassword);
public sealed record DeleteCustomerAccount(string CurrentPassword);
