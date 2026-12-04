namespace Santa.Api.Domain;

public sealed class ForbiddenAccessException(string message) : Exception(message);
