namespace Metriquee.QueryApi.Common;

/// <summary>Helpers for consistent RFC7807 problem responses.</summary>
public static class ApiResults
{
    public static IResult BadRequest(string detail)
    {
        return Results.Problem(detail, statusCode: StatusCodes.Status400BadRequest, title: "Bad Request");
    }

    public static IResult NotFound(string detail)
    {
        return Results.Problem(detail, statusCode: StatusCodes.Status404NotFound, title: "Not Found");
    }

    public static IResult Unauthorized(string detail)
    {
        return Results.Problem(detail, statusCode: StatusCodes.Status401Unauthorized, title: "Unauthorized");
    }

    public static IResult Forbidden(string detail)
    {
        return Results.Problem(detail, statusCode: StatusCodes.Status403Forbidden, title: "Forbidden");
    }

    public static IResult Conflict(string detail)
    {
        return Results.Problem(detail, statusCode: StatusCodes.Status409Conflict, title: "Conflict");
    }

    public static IResult StorageUnavailable(string detail)
    {
        return Results.Problem(detail, statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Storage Unavailable");
    }
}