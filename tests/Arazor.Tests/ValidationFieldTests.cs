using System;
using Arazor.Controls;
using Arazor.Runtime;
using Xunit;

namespace Arazor.Tests;

/// <summary>A form field: its value and its error are tracked, rules run in order, and the first message is kept.</summary>
public sealed class ValidationFieldTests
{
    [Fact]
    public void Rules_run_in_order_and_the_first_message_is_the_error()
    {
        var field = new ValidationField<string>("", Validators.Required(), value => value == "bad" ? "bad" : null);
        Assert.False(field.Validate());
        Assert.Equal("此项必填", field.Error);
        Assert.True(field.HasError);

        field.Value = "bad";
        Assert.Equal("此项必填", field.Error); // writing a value does not validate by itself
        Assert.False(field.Validate());
        Assert.Equal("bad", field.Error);

        field.Value = "good";
        Assert.True(field.Validate());
        Assert.Null(field.Error);
        Assert.False(field.HasError);
    }

    [Fact]
    public void The_value_and_the_error_are_tracked()
    {
        var field = new ValidationField<string>("", Validators.Required());
        using var scope = new ReactiveScope();
        var error = new Signal<string?>("not yet");
        scope.Effect(() => error.Value = field.Error);
        Assert.Null(error.Value);

        Assert.False(field.Validate());
        Assert.Equal("此项必填", error.Value);
        field.ClearError();
        Assert.Null(error.Value);
    }

    [Fact]
    public void A_rule_of_the_caller_can_be_run_by_Validate()
    {
        var field = new ValidationField<int>(3);
        Assert.True(field.Validate(value => value > 0 ? null : "must be positive"));
        Assert.Null(field.Error);
        Assert.False(field.Validate(value => value < 3 ? null : "too big"));
        Assert.Equal("too big", field.Error);
    }
}
