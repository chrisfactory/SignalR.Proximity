using SignalR.Proximity.Core;
using System;

namespace SignalR.Proximity
{
    /// <summary>
    /// The settings of an end point. A configuration section given to AddEndPoint has the same names.
    /// </summary>
    public class ProximityEndPointConfig : ProximityConfigurationCore
    {
        /// <summary>
        /// The address of the server. Its path is ignored: PatternBase gives a prefix to the hubs.
        /// </summary>
        public Uri? UrlBase { get; set; }
    }
}
