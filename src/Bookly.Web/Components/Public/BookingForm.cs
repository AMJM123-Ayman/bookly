using System.ComponentModel.DataAnnotations;

namespace Bookly.Web.Components.Public;

public sealed class BookingForm
{
    [Required(ErrorMessage = "Please enter your name.")]
    [StringLength(80, MinimumLength = 2, ErrorMessage = "Please enter your name.")]
    public string Name { get; set; } = "";

    [Required(ErrorMessage = "We need an email to send your confirmation.")]
    [EmailAddress(ErrorMessage = "That email doesn't look right.")]
    [StringLength(256)]
    public string Email { get; set; } = "";

    [Phone(ErrorMessage = "That phone number doesn't look right.")]
    [StringLength(40)]
    public string? Phone { get; set; }

    [StringLength(500, ErrorMessage = "Keep notes under 500 characters.")]
    public string? Notes { get; set; }
}
