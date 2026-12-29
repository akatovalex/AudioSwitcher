using System.Windows;
using Microsoft.Win32;

namespace AudioSwitch;

public partial class MainWindow
{
    private void ExportPreferences()
    {
        SettingsPopup.IsOpen=false;
        var dialog=new SaveFileDialog
        {
            Filter="AudioSwitch (*.json)|*.json",DefaultExt=".json",AddExtension=true,
            FileName="AudioSwitch-settings.json",OverwritePrompt=true,
            Title=L("Export settings","Экспорт настроек")
        };
        try
        {
            if(dialog.ShowDialog()!=true)return;
            SaveWindowPosition();
            SettingsStore.Export(dialog.FileName,_settings);
            MessageBox.Show(L("Settings exported.","Настройки экспортированы."),"AudioSwitch");
        }
        catch(Exception ex)
        {
            Diagnostics.Log.Write("Export preferences",ex);
            MessageBox.Show(L("Could not export settings. Select a separate writable JSON file.",
                "Не удалось сохранить настройки. Выберите отдельный JSON-файл с правом записи."),"AudioSwitch",
                MessageBoxButton.OK,MessageBoxImage.Warning);
        }
    }

    private void ImportPreferences()
    {
        SettingsPopup.IsOpen=false;
        var dialog=new OpenFileDialog
        {
            Filter="AudioSwitch (*.json)|*.json",CheckFileExists=true,Multiselect=false,
            Title=L("Import settings","Импорт настроек")
        };
        AppSettings? previous=null;
        bool installing=false;
        try
        {
            if(dialog.ShowDialog()!=true)return;
            var next=SettingsStore.Import(dialog.FileName,_settings);
            string ask=L("Replace preferences, favorites, hidden apps and order? Windows startup and local logging will stay unchanged. Your current settings will be backed up.",
                "Заменить настройки, избранное, скрытые приложения и порядок? Автозапуск и журнал останутся без изменений. Текущие настройки сохранятся в резервной копии.");
            if(MessageBox.Show(ask,"AudioSwitch",MessageBoxButton.YesNo,MessageBoxImage.Question,
                MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            SaveWindowPosition();
            previous=SettingsStore.Parse(SettingsStore.ExportBytes(_settings),true);
            SettingsStore.Backup(previous);
            installing=true;
            ApplyPreferences(next);
            SettingsStore.SaveChecked(_settings);
            installing=false;
            MessageBox.Show(L("Settings applied. Previous settings are in","Настройки применены. Предыдущие настройки сохранены в файле")+
                "\n"+System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AudioSwitch","before-import.json"),"AudioSwitch");
        }
        catch(Exception ex)
        {
            Diagnostics.Log.Write("Import preferences",ex);
            bool restored=true;
            if(installing && previous!=null)
            {
                try{ApplyPreferences(previous);SettingsStore.SaveChecked(_settings);}
                catch(Exception failure){restored=false;Diagnostics.Log.Write("Restore previous preferences",failure);}
            }
            string error=restored
                ?L("Could not import the file. Check its format, size (up to 512 KiB) and access permissions. Previous settings are retained.",
                "Импорт не выполнен. Проверьте формат, размер файла (до 512 КиБ) и права доступа. Прежние настройки сохранены.")
                :L("Import failed. Restore before-import.json from the local AudioSwitch folder.",
                "Ошибка импорта. Восстановите before-import.json из папки %LOCALAPPDATA%\\AudioSwitch.");
            MessageBox.Show(error,"AudioSwitch",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
    }
}
