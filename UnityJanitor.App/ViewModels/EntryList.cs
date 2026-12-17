using System.Collections.ObjectModel;
using System.ComponentModel;

namespace UnityJanitor.App.ViewModels;

/// <summary>
/// 条目列表的订阅纪律：item VM 以 PropertyChanged 通知选中变化，页面 VM 订阅之。
/// 订阅/退订必须成对——页面 VM 与 App 同寿命，漏退订会让上一轮的条目经事件引用滞留到下次扫描之后。
/// 各页面的清空/替换都走这里，不再逐页手写一半。
/// </summary>
internal static class EntryList {
    /// <summary>退订全部旧成员后清空（防泄漏）。</summary>
    public static void Clear<T>(ObservableCollection<T> list, PropertyChangedEventHandler handler)
        where T : INotifyPropertyChanged {
        foreach (var item in list)
            item.PropertyChanged -= handler;
        list.Clear();
    }

    /// <summary>整表替换：退订旧成员、清空，再逐个订阅新成员加入（订阅先于加入，不丢中途触发的选中事件）。</summary>
    public static void Replace<T>(ObservableCollection<T> list, PropertyChangedEventHandler handler, IEnumerable<T> items)
        where T : INotifyPropertyChanged {
        Clear(list, handler);
        foreach (var item in items) {
            item.PropertyChanged += handler;
            list.Add(item);
        }
    }
}
