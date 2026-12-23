using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

partial class App {
    void BindHotkeyPage(Window w, Border panel) {
        var rows=panel.Find<StackPanel>("KeyboardRows");
        var caps=panel.Find<WrapPanel>("SelectionCaps");
        var status=panel.Find<TextBlock>("Status");
        var save=panel.Find<Button>("SaveButton");
        var excludedInput=panel.Find<TextBox>("ExcludedAppsInput");
        var excludedStatus=panel.Find<TextBlock>("ExcludedAppsStatus");
        var saveExcluded=panel.Find<Button>("SaveExcludedApps");
        LoadExcludedApps();
        excludedInput.Text=Desktop.FormatExcludedApps(excludedApps);
        saveExcluded.Click+=(s,e)=>{
            var parsed=Desktop.ParseExcludedApps(excludedInput.Text);
            string formatted=Desktop.FormatExcludedApps(parsed);
            try {
                AtomicFile.Save(ExcludedAppsPath, formatted);
                excludedApps=parsed;
                excludedInput.Text=formatted;
                excludedStatus.Text=parsed.Count==0 ? "已清空排除列表。" : "已保存排除列表（共 "+parsed.Count+" 个应用）。";
            } catch(IOException) { excludedStatus.Text="无法保存排除列表。"; }
              catch(UnauthorizedAccessException) { excludedStatus.Text="无法保存排除列表。"; }
        };
        uint m=mods,k=vk;
        var bindingChoice=panel.Find<ComboBox>("BindingChoice");
        int action=SelectionAction;
        var buttons=new List<ToggleButton>();
        var visualKey=(Style)panel.Resources["VisualKey"];
        if(SystemParameters.HighContrast) {
            panel.Resources["CapFill"]=SystemColors.ControlBrush;
            panel.Resources["CapBorder"]=SystemColors.ActiveBorderBrush;
            panel.Resources["CapInk"]=SystemColors.ControlTextBrush;
        }
        Action<uint> refresh=held=>{
            caps.Children.Clear();
            uint flags=held==0 ? m : held;
            foreach(var b in buttons){
                int code=(int)b.Tag;
                b.IsChecked=code<0 ? (flags&(uint)-code)!=0 : k==(uint)code;
            }
            caps.AddKeys(KeyNames(m,k));
            save.IsEnabled=Allowed(action,m,k);
            status.Text=save.IsEnabled?"":"请选择 Ctrl、Alt 或 Shift 搭配键盘主键。";
            status.Visibility=View.Visible(!save.IsEnabled);
        };
        Action<IEnumerable<int>,int> addRow=(codes,indent)=>{
            var row=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(indent,0,0,0)};
            rows.Children.Add(row);
            foreach(int code in codes){
                string name=code==-2?"Ctrl":code==-1?"Alt":code==-4?"Shift":KeyName((uint)code);
                var b=new ToggleButton{Content=name, Tag=code, Style=visualKey};
                if(code<0)b.Width=68;
                if(IsSide((uint)code))b.Width=128;
                if(code==116 || code==120 || code==5)b.Margin=new Thickness(12,2,2,2);
                AutomationProperties.SetName(b,name);
                b.Click+=(s,e)=>{
                    if(code<0)m^=(uint)-code;
                    else{k=(uint)code;uint held=(uint)System.Windows.Input.Keyboard.Modifiers;if(held>0 && held<8)m=held;}
                    refresh(0);
                };
                row.Children.Add(b);buttons.Add(b);
            }
        };
        addRow(Enumerable.Range(112,12),0);
        Action<string,int> keyboardRow=(text,indent)=>addRow(text.Select(c=>(int)c),indent);
        keyboardRow("1234567890",0);
        keyboardRow("QWERTYUIOP",12);
        keyboardRow("ASDFGHJKL",24);
        keyboardRow("ZXCVBNM",44);
        addRow(new[]{-2,-1,-4,5,6},0);
        Action<uint,uint> record=(flags,main)=>{m=flags; k=main; refresh(0);};
        refresh(0);
        bindingChoice.SelectionChanged+=(s,e)=>{
            action=bindingChoice.SelectedIndex-1;
            if(action==SelectionAction) record(mods,vk);
            else record(actionMods[action],actionKeys[action]);
        };
        KeyEventHandler captureKey=(s,e)=>{
            if(!panel.IsVisible || excludedInput.IsKeyboardFocusWithin || e.OriginalSource is TextBoxBase) return;
            var key=e.Key==Key.System ? e.SystemKey : e.Key;
            uint flags=(uint)System.Windows.Input.Keyboard.Modifiers;
            bool down=e.RoutedEvent==UIElement.PreviewKeyDownEvent;
            if(down && (flags>=8 || key==Key.F4 && flags==1)) return;
            uint main=(uint)KeyInterop.VirtualKeyFromKey(key);
            if(main>=160 && main<=165) { e.Handled=true; refresh(flags); }
            else if(down && !IsSide(main) && ValidBinding(7,main)) { e.Handled=true; record(flags,main); }
        };
        w.PreviewKeyDown+=captureKey;
        w.PreviewKeyUp+=captureKey;
        w.PreviewMouseDown+=(s,e)=>{
            if(!panel.IsVisible || excludedInput.IsKeyboardFocusWithin || e.OriginalSource is TextBoxBase)return;
            uint side=e.ChangedButton==MouseButton.XButton1?5u:e.ChangedButton==MouseButton.XButton2?6u:0u;
            uint flags=(uint)System.Windows.Input.Keyboard.Modifiers;
            if(side!=0 && flags<8){e.Handled=true;record(flags,side);}
        };
        save.Click+=(s,e)=>{
            status.Visibility=Visibility.Visible;
            if(hotkeysPaused) SetHotkeysPaused(false);
            if(!(action==SelectionAction ? ActivateBinding(m,k) : BindKeyboard(action,m,k))) {
                status.Text="组合被占用或无法启用，请换一个。";
                return;
            }
            try{
                AtomicFile.Save(BindingPath(action),m+","+k);
                status.Text="快捷键已保存。";
            }catch(IOException){MessageBox.Show(w,"快捷键已生效，但无法保存。");}
             catch(UnauthorizedAccessException){MessageBox.Show(w,"快捷键已生效，但无法保存。");}
        };
        recordCurrentHotkey=(flags,key)=>{if(w.IsActive && panel.IsVisible)record(flags,key);};
    }
}
