using DomainModel;
using Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace DAL;

internal sealed class Repository<T>(ClubContext db) : IRepository<T> where T : Entity
{
    public IQueryable<T> All => db.Set<T>();

    public T Get(int id)
    {
        var entity = db.Set<T>().Find(id);

        if (entity == null)
        {
            throw new ClubException("Запись не найдена. Обновите данные.");
        }

        return entity;
    }

    public void Add(T entity) => db.Add(entity);
    public void Remove(T entity) => db.Remove(entity);
}

public sealed class UnitFactory(IDbContextFactory<ClubContext> contexts) : IUnitFactory
{
    public IUnitOfWork Open() => new UnitOfWork(contexts.CreateDbContext());
}

internal sealed class UnitOfWork(ClubContext db) : IUnitOfWork
{
    private IDbContextTransaction? transaction;
    public IRepository<T> Repo<T>() where T : Entity => new Repository<T>(db);

    public void BeginRead() => transaction = db.Database.BeginTransaction(System.Data.IsolationLevel.RepeatableRead);

    public void BeginWrite()
    {
        transaction = db.Database.BeginTransaction();

        // Одна кассовая операция за раз. После ожидания читаем уже зафиксированные изменения.
        db.Database.ExecuteSqlRaw("SELECT pg_advisory_xact_lock(204104)");
    }

    public void Save() => db.SaveChanges();

    public void Commit()
    {
        Save();
        transaction!.Commit();
    }

    public void Dispose()
    {
        transaction?.Dispose(); // Если не было Commit, PostgreSQL отменяет всю операцию.
        db.Dispose();
    }
}
