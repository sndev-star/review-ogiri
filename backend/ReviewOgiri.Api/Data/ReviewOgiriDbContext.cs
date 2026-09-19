using Microsoft.EntityFrameworkCore;

namespace ReviewOgiri.Api.Data;

// 業務テーブルとMigrationは、機能の設計後に追加する。
public class ReviewOgiriDbContext(DbContextOptions<ReviewOgiriDbContext> options)
    : DbContext(options);
