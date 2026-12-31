namespace SignalR.Proximity.Core
{
    /// <summary>
    /// What the path of a hub is made of: <c>/PatternBase/contract.PatternPostfix.machine</c>. The server and its clients must have the same.
    /// </summary>
    public class ProximityConfigurationCore
    {
        /// <summary>
        /// A prefix, such as <c>/realtime</c>.
        /// </summary>
        public string? PatternBase { get; set; }
        /// <summary>
        /// A suffix, added after a dot.
        /// </summary>
        public string? PatternPostfix { get; set; }
        /// <summary>
        /// Whether the name of the machine is added, after a dot.
        /// </summary>
        public bool PatternMachineNamePostfix { get; set; }
    }
}
