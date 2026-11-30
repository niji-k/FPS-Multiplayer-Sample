using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Modal dialog that asks for a lobby name (task C3).</summary>
public class MakeLobbyDialog : MonoBehaviour
{
    [SerializeField] private TMP_InputField nameInput;
    [SerializeField] private Button createButton;
    [SerializeField] private Button cancelButton;
    [SerializeField] private TMP_Text errorText;

    private Action<string> onSubmit;

    private void Awake()
    {
        createButton.onClick.AddListener(Submit);
        cancelButton.onClick.AddListener(Close);
        nameInput.onSubmit.AddListener(_ => Submit());
        PlayerText.Plain(nameInput); // The default name contains the nickname (A68).
    }

    public void Open(string defaultName, Action<string> submit)
    {
        onSubmit = submit;
        nameInput.text = defaultName;
        errorText.text = string.Empty;
        SetBusy(false);
        gameObject.SetActive(true);
        nameInput.Select();
        nameInput.ActivateInputField();
    }

    public void Close()
    {
        onSubmit = null;
        gameObject.SetActive(false);
    }

    public void SetError(string error) => errorText.text = error ?? string.Empty;

    public void SetBusy(bool busy)
    {
        createButton.interactable = !busy;
        nameInput.interactable = !busy;
        if (busy) errorText.text = "Creating...";
    }

    private void Submit()
    {
        if (createButton.interactable) onSubmit?.Invoke(nameInput.text);
    }
}
