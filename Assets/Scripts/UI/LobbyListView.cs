using System;
using System.Collections.Generic;
using Fps.Protocol;
using UnityEngine;

/// <summary>
/// Fills the lobby list's Content with <see cref="LobbyRow"/> instances and tracks the selection
/// (task C1). Keeps the selection by room id across refreshes.
/// </summary>
public class LobbyListView : MonoBehaviour
{
    [SerializeField] private RectTransform content;
    [SerializeField] private LobbyRow rowPrefab;

    private readonly List<LobbyRow> rows = new List<LobbyRow>();
    private uint selectedRoomId;

    /// <summary>The selected room, or null.</summary>
    public RoomSummary Selected
    {
        get
        {
            foreach (LobbyRow row in rows)
                if (row.Room.RoomId == selectedRoomId) return row.Room;
            return null;
        }
    }

    public event Action SelectionChanged;
    public event Action<RoomSummary> RowActivated;

    public void Show(IReadOnlyList<RoomSummary> rooms)
    {
        // Reuse rows; add or remove only the difference.
        while (rows.Count < rooms.Count)
        {
            LobbyRow row = Instantiate(rowPrefab, content);
            row.Clicked += OnRowClicked;
            row.DoubleClicked += r => RowActivated?.Invoke(r.Room);
            rows.Add(row);
        }
        while (rows.Count > rooms.Count)
        {
            Destroy(rows[rows.Count - 1].gameObject);
            rows.RemoveAt(rows.Count - 1);
        }

        bool selectionFound = false;
        for (int i = 0; i < rooms.Count; i++)
        {
            rows[i].Bind(rooms[i]);
            bool selected = rooms[i].RoomId == selectedRoomId;
            selectionFound |= selected;
            rows[i].SetSelected(selected);
        }
        if (!selectionFound && selectedRoomId != 0)
        {
            selectedRoomId = 0;
            SelectionChanged?.Invoke();
        }
    }

    private void OnRowClicked(LobbyRow clicked)
    {
        selectedRoomId = clicked.Room.RoomId;
        foreach (LobbyRow row in rows) row.SetSelected(row == clicked);
        SelectionChanged?.Invoke();
    }

    /// <summary>Sample rows for when the server is offline (task C1 placeholder data).</summary>
    public static List<RoomSummary> PlaceholderRooms()
    {
        string[] names = { "Sample lobby", "Friday night", "Practice", "Newcomers welcome", "Full house" };
        var list = new List<RoomSummary>();
        for (int i = 0; i < names.Length; i++)
        {
            list.Add(new RoomSummary
            {
                RoomId = 0xFFFF0000u + (uint)i, // Never a real id the server will hand out soon.
                Name = names[i],
                MaxPlayers = 8,
                PlayerCount = (uint)(i * 2 % 9),
                MemberCount = (uint)(i * 2 % 9 + i % 3),
            });
        }
        return list;
    }
}
