using Microsoft.EntityFrameworkCore;

namespace RoadWorks.Api.Infrastructure;

public sealed class RoadWorksDbContext(DbContextOptions<RoadWorksDbContext> options) : DbContext(options)
{
}

