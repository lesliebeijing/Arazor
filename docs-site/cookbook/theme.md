# 切换亮暗主题

在样式表里用 `@theme` 写变量的亮色值和暗色值；标记和 `@style` 规则里用 `var(名字)` 读它。

```razor
@theme {
    Surface: #FFFFFF;
    Ink: #0F172A;

    @dark {
        Surface: #0B1120;
        Ink: #F1F5F9;
    }
}
```

```razor
@using Avalonia.Styling

<StackPanel Spacing="8">
    <Button Content="切换主题" @onClick="Toggle" />
    <Border Background="var(Surface)" Padding="16">
        <TextBlock Text="跟着主题变" Foreground="var(Ink)" />
    </Border>
</StackPanel>

@code {
    private void Toggle()
    {
        if (Application.Current is not { } app) return;
        app.RequestedThemeVariant = app.ActualThemeVariant == ThemeVariant.Dark ? ThemeVariant.Light : ThemeVariant.Dark;
    }
}
```

`var(...)` 是在 effect 里读的：主题变了会重跑读它的绑定，控件实例不变。把样式表加到应用上（`Styles.Add(new AppStyles())`），
具体能读什么类型和 `@theme` 的写法见[设计变量与主题](/reference/styles#设计变量与亮-暗主题-theme)。主题变量只对声明过的属性生效；要按主题切换类名可以用
`[Derived] bool Night => ThemeVariables.Current == ThemeVariant.Dark;`。
