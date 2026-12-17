namespace SmartSofto.Commerce.Application.DTOs
{
    public class ClientProfileDto
    {
        public int Id { get; set; }
        public bool HasClientProfile { get; set; } = true;
        public string? Name { get; set; }
        public string? Email { get; set; }
        public string? PhoneNumber { get; set; }
        public string? Notes { get; set; }
    }
}
