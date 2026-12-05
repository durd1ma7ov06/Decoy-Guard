using Xunit;

namespace DecoyGuard.IntegrationTests;

public sealed class RequiresPostgresFactAttribute : FactAttribute
{
    public RequiresPostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(TestDatabaseConnection.Resolve()))
        {
            Skip = "Alohida PostgreSQL test bazasi sozlanmagan; integratsiya sinovi bajarilmadi.";
        }
    }
}
