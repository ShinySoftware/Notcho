// Stats settings taken out of AppSettings.
// LOCAL: SpeedTestLast

    /// <summary>
    /// The last speed test's result (see <see cref="SpeedTestResult.Serialize"/>). A measurement of this
    /// computer's connection, so it isn't backed up.
    /// </summary>
    public string? SpeedTestLast
    {
        get => this.Text(nameof(this.SpeedTestLast));
        set => this.Set(nameof(this.SpeedTestLast), value ?? "", notify: false);
    }
