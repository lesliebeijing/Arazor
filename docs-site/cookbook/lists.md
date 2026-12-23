# 虚拟列表：筛选与行留存

大数据用 `@template`：控件只为可视区里的行创建。筛选用一个普通状态 + `[Derived]` 或一个 store 计算出来的集合。

```razor
<StackPanel Spacing="8">
    <TextBox @bind-Text="_query" PlaceholderText="筛选" />
    <ListBox ItemsSource="@Visible" @template="row" Height="240" AutoScrollToSelectedItem="False"
             ArazorRuntime.MaxKeptRows="100">
        <TextBlock @key="row.Id" Text="@row.Title" />
    </ListBox>
</StackPanel>

@code {
    public sealed record Row(int Id, string Title);

    private readonly Row[] _all = [new(1, "Alpha"), new(2, "Beta"), new(3, "Gamma")];
    [State] private string _query = "";

    [Derived] private IReadOnlyList<Row> Visible =>
        _all.Where(row => row.Title.Contains(_query, StringComparison.OrdinalIgnoreCase)).ToArray();
}
```

- 行模板的根元素上写 `@key`，滚出去但条目还在列表里的行会留着，滚回来还是原来的展开状态和控件。默认留到条目离开列表；
  `ArazorRuntime.MaxKeptRows="100"` 设一个上限，超过时释放最久没回来的行。
- `ItemsSource` 的集合要在 UI 线程上改；`ReactiveList<T>` 可以直接当来源。没有 `@key` 的行滚走就释放、回来重建。
- `ListBox.SelectedItem` 是 `object`；要强类型绑定见[引用筛选](/reference/)或 `@bind-SelectedItem` 的类型转换。
- 只想“点一下命令行”而不要选中态，用 `RowList`（`@using Arazor.Controls`）的 `@onRowSelected`。

完整对比和 10 万行测量见[虚拟列表](/reference/lists)；真实的多列筛选见 [LogLens](https://github.com/lesliebeijing/Arazor/tree/main/samples/LogLens)。
