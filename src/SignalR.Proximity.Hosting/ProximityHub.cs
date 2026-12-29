using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using System.Threading.Tasks;

namespace SignalR.Proximity.Hosting
{
    /// <summary>
    /// Represents a Proximity hub.
    /// </summary>
    /// <typeparam name="TContract">The contract type.</typeparam>
    public class ProximityHub<TContract> : Hub
    {
        /// <summary>
        /// Interacts with the hub.
        /// </summary>
        /// <param name="request">The hub request.</param>
        /// <param name="metaArgs">The metadata arguments.</param>
        /// <returns>A task that completes once the request is processed. An invalid request ends in a <see cref="HubException"/>.</returns>
        public virtual Task Interact(ProximityHubRequest request, object[] metaArgs) =>
            this.ResolveInteractAsync(request, metaArgs, ContractMethods<TContract>.ByKey, Options);

        private ProximityHubOptions Options =>
            Context.GetHttpContext()?.GetEndpoint()?.Metadata.GetMetadata<ProximityHubOptions>() ?? ProximityHubOptions.Default;

        //public override Task OnConnectedAsync()
        //{
        //    var httpContext = Context.GetHttpContext();
        //    var request = httpContext.Request;
        //    var cnxId = Context.ConnectionId;
        //    var user = Context.User;  
        //    var userId = Context.UserIdentifier; 
        //    return base.OnConnectedAsync();
        //}

        //public override Task OnDisconnectedAsync(Exception? exception)
        //{
        //    return base.OnDisconnectedAsync(exception);
        //}
    }
}
