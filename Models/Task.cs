using System;
using System.Collections.Generic;

namespace pr9_TRPO.Models;

public partial class Task
{
    public int Id { get; set; }

    public string Title { get; set; } = null!;

    public string Description { get; set; } = null!;

    public string OwnerLogin { get; set; } = null!;

    public bool IsCompleted { get; set; }
}
