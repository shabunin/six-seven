#nullable enable
using System;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;

namespace System.Web;

/// <summary>An error that a web server answers with. Apps use it for errors of their own clients.</summary>
public class HttpException : ExternalException
{
    private readonly int _status = 500;

    public HttpException() { }
    public HttpException(string? message) : base(message) { }
    public HttpException(string? message, int hr) : base(message) => HResult = hr;
    public HttpException(string? message, Exception? innerException) : base(message, innerException) { }
    public HttpException(int httpCode, string? message) : base(message) => _status = httpCode;
    public HttpException(int httpCode, string? message, int hr) : base(message) => (_status, HResult) = (httpCode, hr);
    public HttpException(int httpCode, string? message, Exception? innerException) : base(message, innerException) => _status = httpCode;
    protected HttpException(SerializationInfo info, StreamingContext context) : base(info, context) { }

    public int GetHttpCode() => _status;
    public string? GetHtmlErrorMessage() => null;
    public int WebEventCode => 0;
}
