#:package Microsoft.Extensions.DependencyInjection@10.0.16
#:property PublishAot=false

// Check for cqrs-mediator-002 (marked answer: c).
// Publishes an order's event as in the question, in a scope; no handler may run. Then it asks the container for the
// handlers of each type. As a control, the same mediator must reach the same handler if the variable has the type of
// the event. Option a needs the root provider to skip a scoped service, option b needs the event to have lost its
// type, and option d needs the closed registration not to be found at all.

using Microsoft.Extensions.DependencyInjection;

const string marked = "c";

var collection = new ServiceCollection();
collection.AddScoped<IEventHandler<OrderPlaced>, SendConfirmation>();
collection.AddScoped<Mediator>();
await using var root = collection.BuildServiceProvider();
await using var scope = root.CreateAsyncScope();
var mediator = scope.ServiceProvider.GetRequiredService<Mediator>();
var order = new Order();
order.Place();

#pragma warning disable format
// --- snippet statements ---
foreach (IDomainEvent domainEvent in order.DomainEvents)
    await mediator.PublishAsync(domainEvent);
// --- end snippet statements ---
#pragma warning restore format

var question = SendConfirmation.Calls;
var runtimeType = order.DomainEvents[0].GetType().Name;
var forInterface = scope.ServiceProvider.GetServices<IEventHandler<IDomainEvent>>().Count();
var forEvent = scope.ServiceProvider.GetServices<IEventHandler<OrderPlaced>>().Count();
var fromRoot = root.GetServices<IEventHandler<OrderPlaced>>().Count();
await mediator.PublishAsync((OrderPlaced)order.DomainEvents[0]);
var withConcreteType = SendConfirmation.Calls - question;

var controls = question == 0 && forEvent == 1;
var observed = $"with the question's loop the handler runs {question} times, with a variable of the event's type {withConcreteType} time(s); "
    + $"the event's type at run time is {runtimeType}; handlers found for IDomainEvent: {forInterface}, for OrderPlaced: {forEvent}, from the root provider: {fromRoot}";
var options = new Dictionary<string, bool>
{
    ["a"] = fromRoot == 0,
    ["b"] = runtimeType != nameof(OrderPlaced),
    ["c"] = forInterface == 0 && withConcreteType == 1,
    ["d"] = withConcreteType == 0,
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL cqrs-mediator-002: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS cqrs-mediator-002: {observed}; only option {marked} matches");
return 0;

interface IDomainEvent;

record OrderPlaced(int OrderId) : IDomainEvent;

interface IEventHandler<TEvent> where TEvent : IDomainEvent
{
    Task HandleAsync(TEvent domainEvent);
}

class SendConfirmation : IEventHandler<OrderPlaced>
{
    public static int Calls { get; private set; }

    public Task HandleAsync(OrderPlaced domainEvent)
    {
        Calls++;
        return Task.CompletedTask;
    }
}

class Order
{
    public List<IDomainEvent> DomainEvents { get; } = [];

    public void Place() => DomainEvents.Add(new OrderPlaced(7));
}

// --- snippet types ---
class Mediator(IServiceProvider services)
{
    public async Task PublishAsync<TEvent>(TEvent domainEvent) where TEvent : IDomainEvent
    {
        foreach (var handler in services.GetServices<IEventHandler<TEvent>>())
            await handler.HandleAsync(domainEvent);
    }
}
