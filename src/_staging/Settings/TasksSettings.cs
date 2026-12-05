// Tasks settings taken out of AppSettings.
// LOCAL: Tasks

    /// <summary>The task list, as JSON (see <see cref="TasksService"/>).</summary>
    public string? Tasks
    {
        get => this.Text(nameof(this.Tasks));
        set => this.Set(nameof(this.Tasks), value ?? "", notify: false);
    }
