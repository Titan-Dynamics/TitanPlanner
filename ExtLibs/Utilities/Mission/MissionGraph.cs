using System.Collections.Generic;
using static MissionPlanner.Utilities.Mission.CommandUtils;

namespace MissionPlanner.Utilities.Mission
{
    /// <summary>
    /// A positional waypoint in the mission graph, created for each mission
    /// item that satisfies <see cref="CommandUtils.IsNode"/>.
    /// </summary>
    public sealed class MissionNode
    {
        /// <summary>0-based index into the original mission item list.</summary>
        public int MissionIndex { get; }
        public Locationwp Command { get; }
        public List<MissionEdge> IncomingEdges { get; } = new List<MissionEdge>();
        public List<MissionEdge> OutgoingEdges { get; } = new List<MissionEdge>();
        /// <summary>
        /// Whether the vehicle stops here for what comes before the next node, such as a delay.
        /// </summary>
        public bool StopsHere { get; internal set; }

        public MissionNode(int missionIndex, Locationwp command)
        {
            MissionIndex = missionIndex;
            Command = command;
        }
    }

    /// <summary>
    /// A directed edge between two mission nodes: either a sequential
    /// transition or a jump (DO_JUMP / DO_JUMP_TAG).
    /// </summary>
    public sealed class MissionEdge
    {
        public MissionNode FromNode { get; }
        public MissionNode ToNode { get; }
        public bool IsJump { get; }
        /// <summary>
        /// For jump edges: positive = finite repeats, negative = infinite.
        /// </summary>
        public int? JumpRepeat { get; }

        public MissionEdge(MissionNode fromNode, MissionNode toNode, bool isJump, int? jumpRepeat = null)
        {
            FromNode = fromNode;
            ToNode = toNode;
            IsJump = isJump;
            JumpRepeat = jumpRepeat;
        }

        public override string ToString()
        {
            return $"{(IsJump ? "Jump" : "Seq")}: {FromNode} -> {ToNode}";
        }
    }

    /// <summary>
    /// A non-navigated label in the mission sequence (DO_LAND_START, JUMP_TAG, etc.)
    /// that points to the next graph node at or after its position.
    /// </summary>
    public sealed class MissionBookmark
    {
        /// <summary>0-based index into the original mission item list.</summary>
        public int MissionIndex { get; }
        public Locationwp Command { get; }
        /// <summary>The first graph node the mission comes to from this bookmark.</summary>
        public MissionNode Target { get; }

        public MissionBookmark(int missionIndex, Locationwp command, MissionNode target)
        {
            MissionIndex = missionIndex;
            Command = command;
            Target = target;
        }
    }

    /// <summary>
    /// Directed graph of mission waypoints with sequential and jump edges.
    /// Constructed via <see cref="Create"/>.
    /// </summary>
    public sealed class MissionGraph
    {
        public IReadOnlyList<MissionNode> Nodes { get; }
        public IReadOnlyList<MissionEdge> Edges { get; }
        public IReadOnlyList<MissionBookmark> Bookmarks { get; }
        public readonly PointLatLngAlt Home;

        private readonly IReadOnlyList<MissionNode> firstAtOrAfter;
        private readonly IReadOnlyList<MissionNode> lastAtOrBefore;

        private MissionGraph(List<MissionNode> nodes,
                            List<MissionEdge> edges,
                            List<MissionBookmark> bookmarks,
                            PointLatLngAlt home,
                            List<MissionNode> firstAtOrAfter,
                            List<MissionNode> lastAtOrBefore)
        {
            Nodes = nodes;
            Edges = edges;
            Bookmarks = bookmarks;
            Home = home;
            this.firstAtOrAfter = firstAtOrAfter;
            this.lastAtOrBefore = lastAtOrBefore;
        }

        // a node the mission goes on to, and whether by a jump
        private sealed class Way
        {
            public MissionNode Node;
            public bool IsJump;
            public int? JumpRepeat;
        }

        /// <summary>
        /// The nodes the mission goes on to from an item, as AP_Mission::get_next_cmd finds them: on to the next node,
        /// following each jump on the way, through further ones it leads to, and past it unless it repeats forever. A
        /// jump to nowhere (a target that isn't there, such as one just added in the planner) is passed over.
        /// </summary>
        private static List<Way> WaysFrom(int start, List<Locationwp> missionitems,
            Dictionary<int, MissionNode> missionToNode, Dictionary<int, int> jumpTags)
        {
            var found = new List<Way>();
            var followed = new HashSet<int>();

            void Follow(int index, bool isJump, int? repeat)
            {
                for (int i = index; i < missionitems.Count; i++)
                {
                    if (missionToNode.TryGetValue(i, out var node))
                    {
                        found.Add(new Way { Node = node, IsJump = isJump, JumpRepeat = repeat });
                        return;
                    }

                    var item = missionitems[i];
                    if (!IsJumpCommand(item.id) || GetJumpCount(item) == 0)
                    {
                        continue;
                    }
                    if (TryGetJumpTarget(item, jumpTags, out int target) && target >= 0 && target < missionitems.Count &&
                        followed.Add(i))
                    {
                        Follow(target, true, repeat ?? GetJumpCount(item));
                    }
                    if (GetJumpCount(item) < 0)
                    {
                        return;
                    }
                }
            }

            Follow(start, false, null);
            return found;
        }

        /// <summary>
        /// Builds the graph. Mission items are 0-indexed (home is not in the list).
        /// </summary>
        public static MissionGraph Create(PointLatLngAlt home, List<Locationwp> missionitems)
        {
            var nodes = new List<MissionNode>();
            var edges = new List<MissionEdge>();
            var bookmarks = new List<MissionBookmark>();

            // Map from mission index (0-based) to node indices
            var missionToNode = new Dictionary<int, MissionNode>();
            var jumpTags = new Dictionary<int, int>(); // key=tag, value=mission index
            for (int i = 0; i < missionitems.Count; i++)
            {
                var cmd = missionitems[i];
                if (IsNode(cmd))
                {
                    var node = new MissionNode(i, cmd);
                    nodes.Add(node);
                    missionToNode[i] = node;
                }
                // duplicate tags: the first one wins, as in AP_Mission::get_index_of_jump_tag
                if (cmd.id == (ushort)MAVLink.MAV_CMD.JUMP_TAG && !jumpTags.ContainsKey((int)cmd.p1))
                {
                    jumpTags[(int)cmd.p1] = i;
                }
            }

            // where the mission goes on to from each node, the ways in its own order before the jumps
            var ways = new Dictionary<MissionNode, List<Way>>();
            foreach (var node in nodes)
            {
                // one that never ends has nothing after it, but the vehicle can take off again from a return to launch
                var after = IsTerminal(node.Command.id) && !EndsOnGround(node.Command.id)
                    ? new List<Way>()
                    : WaysFrom(node.MissionIndex + 1, missionitems, missionToNode, jumpTags);
                if (EndsOnGround(node.Command.id))
                {
                    after.RemoveAll(way => !IsTakeoff(way.Node.Command.id));
                }
                ways[node] = after;
                for (int i = node.MissionIndex + 1; i < missionitems.Count && !missionToNode.ContainsKey(i); i++)
                {
                    if (IsJumpCommand(missionitems[i].id))
                    {
                        break;
                    }
                    node.StopsHere |= IsStopInPlace(missionitems[i]);
                }
            }
            foreach (var isJump in new[] { false, true })
            {
                foreach (var node in nodes)
                {
                    foreach (var way in ways[node])
                    {
                        if (way.IsJump != isJump || node.OutgoingEdges.Exists(e => e.ToNode == way.Node))
                        {
                            continue;
                        }
                        var edge = new MissionEdge(node, way.Node, isJump, way.JumpRepeat);
                        edges.Add(edge);
                        node.OutgoingEdges.Add(edge);
                        way.Node.IncomingEdges.Add(edge);
                    }
                }
            }

            // Build the firstAtOrAfter and lastAtOrBefore lists, and bookmarks
            var firstAtOrAfter = new List<MissionNode>(new MissionNode[missionitems.Count]);
            MissionNode next = null;
            for (int i = missionitems.Count - 1; i >= 0; i--)
            {
                if (missionToNode.TryGetValue(i, out var node))
                {
                    next = node;
                }
                firstAtOrAfter[i] = next;
                if (IsBookmark(missionitems[i].id))
                {
                    var target = WaysFrom(i, missionitems, missionToNode, jumpTags);
                    bookmarks.Add(new MissionBookmark(i, missionitems[i],
                        (target.Find(way => !way.IsJump) ?? target.Find(way => true))?.Node));
                }
            }

            var lastAtOrBefore = new List<MissionNode>(new MissionNode[missionitems.Count]);
            MissionNode last = null;
            for (int i = 0; i < missionitems.Count; i++)
            {
                if (missionToNode.TryGetValue(i, out var node))
                {
                    last = node;
                }
                lastAtOrBefore[i] = last;
            }

            return new MissionGraph(nodes, edges, bookmarks, home, firstAtOrAfter, lastAtOrBefore);
        }

        /// <summary>
        /// O(1) lookup from a 0-based mission item index to the nearest node
        /// at or after that position, or null if no nodes follow.
        /// </summary>
        public MissionNode FirstNodeAtOrAfter(int missionIndex)
        {
            if (missionIndex >= firstAtOrAfter.Count)
            {
                return null;
            }
            if (missionIndex < 0)
            {
                missionIndex = 0;
            }
            return firstAtOrAfter[missionIndex];
        }

        /// <summary>
        /// O(1) lookup from a 0-based mission item index to the nearest node
        /// at or before that position, or null if no nodes precede it.
        /// </summary>
        public MissionNode LastNodeAtOrBefore(int missionIndex)
        {
            if (missionIndex < 0)
            {
                return null;
            }
            if (missionIndex >= lastAtOrBefore.Count)
            {
                missionIndex = lastAtOrBefore.Count - 1;
            }
            return lastAtOrBefore[missionIndex];
        }
    }
}
