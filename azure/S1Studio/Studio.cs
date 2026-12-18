using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace S1Studio;

public sealed class Studio
{
    [Function("Studio")]
    public Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", "head", "post", "options", Route = "{*path}")]
        HttpRequest request, CancellationToken cancellation)
    {
        var path = request.Path.Value?.TrimEnd('/') ?? "";
        if (path == "/api/proxy")
            return Proxy.Handle(request, cancellation);
        if (path == "/api/mock-systemone/v1/systemone" && HttpMethods.IsPost(request.Method))
            return Simulator.Handle(request, cancellation);

        IActionResult result = HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method)
            ? StaticSite.Serve(request, path)
            : new StatusCodeResult(405);
        return Task.FromResult(result);
    }
}
