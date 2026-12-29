using Microsoft.Data.SqlClient;

namespace __PROJECT__.Infrastructure.Data;

public static class DbExceptionHelper
{
    public static bool IsUniqueViolation(Exception exception)
    {
        for (Exception? current = exception; current != null; current = current.InnerException)
        {
            if (current is SqlException sql && sql.Number is 2601 or 2627)
            {
                return true;
            }
        }

        return false;
    }
}
