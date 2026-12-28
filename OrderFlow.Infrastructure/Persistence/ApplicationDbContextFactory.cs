using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace OrderFlow.Infrastructure.Persistence;

public sealed class ApplicationDbContextFactory : IDesignTimeDbContextFactory<ApplicationDbContext>
{
	public ApplicationDbContext CreateDbContext(string[] args)
	{
		// Bundle generation needs the provider, not credentials; execution supplies --connection.
		var options = new DbContextOptionsBuilder<ApplicationDbContext>()
			.UseSqlServer()
			.Options;

		return new ApplicationDbContext(options);
	}
}
