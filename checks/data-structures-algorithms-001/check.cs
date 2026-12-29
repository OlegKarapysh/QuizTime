// Check for data-structures-algorithms-001 (marked answer: c).
// Runs the question's code unchanged and one version per option on the same tickets. An option matches if the tickets
// come out by priority and, within a priority, in the order they came in. The question's code must get only the first
// part right. OrderBy, which the explanation recommends, must give the wanted order too.

const string marked = "c";

(string Ticket, int Priority)[] incoming =
[
    ("T1", 2), ("T2", 1), ("T3", 2), ("T4", 1), ("T5", 2), ("T6", 1), ("T7", 2), ("T8", 1), ("T9", 2), ("T10", 1),
];
const string wanted = "T2 T4 T6 T8 T10 T1 T3 T5 T7 T9";

var captured = new StringWriter();
var stdout = Console.Out;
Console.SetOut(captured);

// --- snippet statements ---
var queue = new PriorityQueue<string, int>();

foreach (var (ticket, priority) in incoming)
{
    queue.Enqueue(ticket, priority);
}

while (queue.TryDequeue(out var next, out _))
{
    Console.WriteLine(next);
}
// --- end snippet statements ---

Console.SetOut(stdout);
var question = captured.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
var priorities = incoming.ToDictionary(t => t.Ticket, t => t.Priority);

var range = new PriorityQueue<string, int>();
range.EnqueueRange(incoming);

var withComparer = new PriorityQueue<string, int>(Comparer<int>.Create((x, y) => x == y ? 1 : x.CompareTo(y)));
foreach (var (ticket, priority) in incoming) withComparer.Enqueue(ticket, priority);

var numbered = new PriorityQueue<string, (int, long)>();
var number = 0L;
foreach (var (ticket, priority) in incoming) numbered.Enqueue(ticket, (priority, number++));

var results = new Dictionary<string, string>
{
    ["a"] = Drain(range),
    ["b"] = Drain(withComparer),
    ["c"] = Drain(numbered),
    ["d"] = WithSortedList(),
};
var controls = question.Length == incoming.Length
    && question.Select(t => priorities[t]).SequenceEqual(incoming.Select(t => t.Priority).Order())
    && string.Join(" ", question) != wanted
    && string.Join(" ", incoming.OrderBy(t => t.Priority).Select(t => t.Ticket)) == wanted;

var observed = $"question [{string.Join(" ", question)}], " + string.Join(", ", results.Select(r => $"{r.Key} [{r.Value}]"));
var matching = results.Where(r => controls && r.Value == wanted).Select(r => r.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL data-structures-algorithms-001: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS data-structures-algorithms-001: {observed}; only option {marked} matches");
return 0;

static string Drain<T>(PriorityQueue<string, T> queue)
{
    var tickets = new List<string>();
    while (queue.TryDequeue(out var ticket, out _)) tickets.Add(ticket);
    return string.Join(" ", tickets);
}

string WithSortedList()
{
    var list = new SortedList<int, string>();
    try
    {
        foreach (var (ticket, priority) in incoming) list.Add(priority, ticket);
        return string.Join(" ", list.Values);
    }
    catch (ArgumentException)
    {
        return "ArgumentException";
    }
}
