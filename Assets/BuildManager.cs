using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class BuildManager : MonoBehaviour
{
    [Header("Каталог всех объектов")]
    public List<BuildableItem> catalog = new List<BuildableItem>();

    public int RoadLanes { get; private set; } = 1;

    public void SetRoadLanes(int count)
    {
        RoadLanes = Mathf.Clamp(count, 1, 3);
    }

    public int BridgeLanes { get; private set; } = 1;

    public void SetBridgeLanes(int count)
    {
        BridgeLanes = Mathf.Clamp(count, 1, 3);
    }

    public bool RoadCurbs { get; private set; }

    public void SetRoadCurbs(bool enabled)
    {
        RoadCurbs = enabled;
    }

    private int currentIndex = 0;

    public BuildableItem CurrentItem
    {
        get
        {
            if (catalog != null && catalog.Count > 0 && currentIndex < catalog.Count)
            {
                BuildableItem item = catalog[currentIndex];
                return RoadCurbs && item != null && item.curbVariant != null ? item.curbVariant : item;
            }
            return null;
        }
    }

    // Этот метод вызывается кнопками из VR-меню (передаем ID элемента из списка)
    public void SetBuildMode(int index)
    {
        if (index >= 0 && index < catalog.Count)
        {
            currentIndex = index;
            Debug.Log("Выбран режим строительства: " + catalog[currentIndex].itemName);
        }
    }
}
