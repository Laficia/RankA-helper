using HuntHelper.Managers.MapData.Models;
using HuntHelper.Utilities;
using Newtonsoft.Json;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace HuntHelper.Managers.MapData;

public class MapDataManager
{
    //dict storing map id and corresponding spawn points
    public List<MapSpawnPoints> SpawnPointsList { get; private set; }
    public List<MapSpawnPoints> ImportedList { get; private set; }

    public bool ErrorPopUpVisible = false;
    public string ErrorMessage = string.Empty;

    //private readonly DalamudPluginInterface _pluginInterface;
    private readonly string _filePath;

    public MapDataManager(string filePath)
    {
        //this._pluginInterface = pluginInterface;
        _filePath = filePath;
        SpawnPointsList = new List<MapSpawnPoints>();
        ImportedList = new List<MapSpawnPoints>();
        LoadSpawnPointData();
    }

    public void LoadSpawnPointData()
    {
        ErrorMessage = string.Empty;

        if (!File.Exists(_filePath))
        {
            ErrorPopUpVisible = true;
            ErrorMessage = $"Can't find {_filePath}";
            return;
        }

        var data = JsonConvert.DeserializeObject<List<MapSpawnPoints>>(File.ReadAllText(_filePath));
        if (data != null) SpawnPointsList = data;
    }

    public void SaveSpawnPointData()
    {
        var data = JsonConvert.SerializeObject(SpawnPointsList, Formatting.Indented);
        File.WriteAllText(_filePath, data);
    }

    // Imports can replace individual entries. Always look up the current map in list order.
    internal MapSpawnPoints? FindMap(uint mapID)
    {
        foreach (var map in SpawnPointsList)
            if (map.MapID == mapID) return map;
        return null;
    }

    public List<SpawnPointPosition> GetSpawnPoints(uint mapID) => FindMap(mapID)?.Positions ?? new();

    public bool IsRecording(uint mapID) => FindMap(mapID)?.Recording == true;

    public void ClearTakenSpawnPoints(uint mapid)
    {
        var map = FindMap(mapid);
        if (map == null) return;
        map.Positions.ForEach(sp => sp.Taken = false);
    }

    public void ClearAllTakenSpawnPoints()
    {
        SpawnPointsList.ForEach(msp =>
        {
            if (msp.Recording)
            {
                msp.Recording = false;
                msp.Positions.ForEach(sp => sp.Taken = false);
            }
        });
    }

    public void Import(string importCode)
    {
        ImportedList.Clear();
        var tempList = ExportImport.Import(importCode, ImportedList);
        if (tempList.Count > 0) ImportedList.AddRange(tempList);
    }

    public void ImportOverwrite()
    {
        foreach (var msp in ImportedList)
        {
            var index = SpawnPointsList.FindIndex(item => item.MapID == msp.MapID);
            SpawnPointsList[index] = msp;
        }
        ImportedList.Clear();
    }

    public void ImportOnlyNew()
    {
        foreach (var msp in ImportedList)
        {
            var index = SpawnPointsList.FindIndex(item => item.MapID == msp.MapID);
            var toUpdate = SpawnPointsList[index].Positions;
            for (int i = 0; i < msp.Positions.Count; i++)
            {   //update new taken positions
                if (msp.Positions[i].Taken) toUpdate[i].Taken = true;
            }
        }
        ImportedList.Clear();
    }

    public void SortSpawnlistByRecordingStatus()
    {
        Sort(0, 1);
    }

    private void Sort(int previous, int current)
    {
        if (previous < 0) return;
        if (current >= SpawnPointsList.Count) return;
        //if prev false, curr true, swap
        if (!SpawnPointsList[previous].Recording && SpawnPointsList[current].Recording)
        {
            (SpawnPointsList[previous], SpawnPointsList[current]) =
                (SpawnPointsList[current], SpawnPointsList[previous]);
        }
        Sort(previous + 1, current + 1);
    }

    public override string ToString()
    {
        var text = string.Empty;

        foreach (var map in SpawnPointsList)
        {
            text += $"{MapHelpers.GetMapName(map.MapID)} - {map.MapID}\n" +
                    $"-------------------\n";
            foreach (var sp in map.Positions)
            {
                text += $"({sp.Position.X:00.00}), ({sp.Position.Y:00.00}) \t A：{(sp.A ? "是" : "否")} B：{(sp.B ? "是" : "否")} S：{(sp.S ? "是" : "否")}\n";
            }
            text += $"-----------------------------------------\n";
        }
        return text;
    }
}
