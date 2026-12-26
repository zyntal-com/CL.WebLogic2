using CL.WebLogic.Forms.Validation;
using Showcase.Orders;

namespace Showcase.Forms;

/// <summary>Rules that need more than one field, or the shop's own data. Errors land next to the field, like the others.</summary>
public sealed class OrderFormValidator : IWebFormValidator<OrderForm>
{
    private readonly OrderDesk _desk;
    private readonly TimeProvider _time;

    /// <summary>Creates the validator.</summary>
    public OrderFormValidator(OrderDesk desk, TimeProvider time)
    {
        _desk = desk;
        _time = time;
    }

    /// <inheritdoc/>
    public ValueTask ValidateAsync(OrderForm model, WebFormValidationContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(context);
        var today = DateOnly.FromDateTime(_time.GetLocalNow().DateTime);
        if (model.Status == nameof(OrderStatus.Draft) && model.DeliverOn < today)
            context.AddError(nameof(OrderForm.DeliverOn), "A draft cannot be delivered in the past.");
        if (model.Shipping == "van" && model.DeliverOn is { DayOfWeek: DayOfWeek.Sunday })
            context.AddError(nameof(OrderForm.DeliverOn), "The van does not drive on Sundays.");
        if (model.Labels.Contains("express") && model.Shipping == "pickup")
            context.AddError(nameof(OrderForm.Labels), "An order that is picked up cannot be express.");
        return ValueTask.CompletedTask;
    }

    /// <summary>Needs the order's number, so the page asks after binding.</summary>
    public async Task<string?> TitleErrorAsync(OrderForm model, int number, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        return model.Title is { } title && await _desk.TitleTakenAsync(title, model.Customer, number, cancellationToken).ConfigureAwait(false)
            ? $"{model.Customer} already has an order called “{title.Trim()}”."
            : null;
    }
}
