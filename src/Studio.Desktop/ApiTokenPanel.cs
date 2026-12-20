using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using Studio.Core;

namespace Studio.Desktop;

internal sealed class ApiTokenPanel : StackPanel
{
    private readonly StudioKey store;
    private readonly PasswordBox key = new() { Name = "ApiTokenInput", MaxLength = 512, PasswordChar = '*', Margin = new Thickness(0, 6, 0, 8) };
    private readonly TextBlock source = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly Button save = new() { Name = "SaveApiToken", Content = "Save encrypted" };
    private readonly Button check = new() { Content = "Check connection", Margin = new Thickness(8, 0, 0, 0) };

    internal ApiTokenPanel(StudioKey store, bool allowTemporary = false)
    {
        this.store = store;
        Children.Add(new Label { Content = allowTemporary ? "OpenRouter key · use once or save" : "New OpenRouter key", Target = key, Padding = new Thickness() });
        Children.Add(source);
        Children.Add(key);
        var actions = new WrapPanel();
        ActionVisual.Apply(save, "Project", ActionVisual.Save);
        actions.Children.Add(save);
        actions.Children.Add(check);
        Children.Add(actions);
        Children.Add(status);
        save.Click += (_, _) => Save();
        check.Click += async (_, _) => await Check();
        key.PasswordChanged += (_, _) => { save.IsEnabled = HasDraft; status.Text = ""; };
        Unloaded += (_, _) => key.Clear();
        save.IsEnabled = false;
        RefreshSource();
    }

    internal bool IsChecking { get; private set; }
    private bool HasDraft
    {
        get
        {
            using var masked = key.SecurePassword;
            return masked.Length != 0;
        }
    }

    internal string ResolveKey() => HasDraft ? key.Password.Trim() : store.Load();

    private void RefreshSource()
    {
        source.Text = store.HasSavedKey ? "Uses the encrypted key saved for this Windows account."
            : StudioKey.EnvironmentKey.Length > 0 ? "Uses the key from the environment." : "No key configured.";
    }

    private void Save()
    {
        try
        {
            store.Save(key.Password);
            key.Clear();
            RefreshSource();
            status.Text = "Saved for this Windows account. Use Check connection to verify it.";
        }
        catch (ArgumentException) { status.Text = "Enter a valid OpenRouter key without spaces."; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception)
        { status.Text = "Could not save the key. Check access to local Windows storage."; }
    }

    private async Task Check()
    {
        if (IsChecking) return;
        IsChecking = true;
        IsEnabled = false;
        status.Text = "Checking OpenRouter…";
        try
        {
            var candidate = ResolveKey();
            if (!StudioKey.IsValidInput(candidate)) { status.Text = "Enter a valid OpenRouter key first."; return; }
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(15) };
            await new OpenRouterImageClient(http).CheckKey(candidate, CancellationToken.None);
            status.Text = "Key authenticated. No image request sent.";
        }
        catch (HttpRequestException e) when (e.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        { status.Text = "OpenRouter rejected the key. Check or replace it."; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or Win32Exception)
        { status.Text = "Could not read the saved key. Enter a new key to replace it."; }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        { status.Text = "OpenRouter could not verify the key. Check your connection and try again."; }
        finally { IsChecking = false; IsEnabled = true; }
    }
}

