# Configuration Sample

This sample shows off the properties that can be supplied to YARP via configuration. In this case its using appsettings.json, but the same configuration properties could be supplied through code instead. See [ReverseProxy.Code.Sample](../ReverseProxy.Code.Sample) for an example

The [configuration file](appsettings.json) includes all the settings that are currently supported by YARP.

The configuration shows two routes and two clusters:
- minimalRoute which will map to any URL
  - Routes to cluster "minimalCluster" which has one destination "www.example.com"
- `allRouteProps`
  - Requests must meet these conditions:
    - The path matches `/download/{**remainder}`, which includes `/download` and paths under it.
    - The host is `localhost`, `www.aaaaa.com` or `www.bbbbb.com`.
    - The HTTP method must be `GET` or `PUT`. For a CORS preflight (`OPTIONS`), this check uses `Access-Control-Request-Method`.
    - A `MyCustomHeader` value exactly matches `value1`, `value2` or `another value`, including case.
    - A `MyQueryParameter` value exactly matches `value1`, `value2` or `another value`, including case.
  - The route disables CORS. A matching preflight returns `204 No Content` without forwarding.
  - YARP sets the `MyHeader` header to `MyValue` on forwarded requests.
  - YARP forwards requests to cluster `allClusterProps`, which has two destinations, https://dotnet.microsoft.com and https://10.20.30.40.
    - Requests will be [load balanced](https://learn.microsoft.com/aspnet/core/fundamentals/servers/yarp/load-balancing) between destinations using a "PowerOfTwoChoices" algorithm, which picks two destinations at random, then uses the least loaded of the two.
    - It includes [session affinity](https://learn.microsoft.com/aspnet/core/fundamentals/servers/yarp/session-affinity) using a cookie which will ensure subsequent requests from the same client go to the same host.
    - It is configured to have both active and passive [health checks](https://learn.microsoft.com/aspnet/core/fundamentals/servers/yarp/dests-health-checks) - note the second destination will timeout for active checks (unless you have a host with that IP on your network)
    - It includes [HttpClient configuration](https://learn.microsoft.com/aspnet/core/fundamentals/servers/yarp/http-client-config) setting outbound connection properties
    - HttpRequest properties defaulting to HTTP/2 with a 2min timeout

The other files in the sample are the same as the getting started instructions.

To make a request that would be successful against the second route, you will need a client request similar to:

```bash
curl -v -k -X GET -H "MyCustomHeader: value1" https://localhost:5001/download?MyQueryParameter=value1
```