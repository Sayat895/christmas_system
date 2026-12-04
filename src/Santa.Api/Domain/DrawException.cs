namespace Santa.Api.Domain;

public sealed class DrawException(string message) : Exception(message);
