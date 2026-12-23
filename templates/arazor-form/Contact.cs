namespace ArazorApp;

/// <summary>One contact in the list. A record is replaced whole when it changes, so the list never needs deep observation.</summary>
public sealed record Contact(int Id, string Name, string Email);
