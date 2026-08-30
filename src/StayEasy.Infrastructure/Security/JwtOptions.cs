namespace StayEasy.Infrastructure.Security;

public class JwtOptions
{
    public required string SigningKey { get; set; }
    public string Issuer { get; set; } = "StayEasy";
    public string Audience { get; set; } = "StayEasyClient";
    public int ExpiryMinutes { get; set; } = 120;
}
