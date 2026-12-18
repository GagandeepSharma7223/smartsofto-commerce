using Microsoft.AspNetCore.Mvc;

namespace SmartSofto.Commerce.Api.Controllers
{
    [ApiController]
    [Route("[controller]")]
    public class HomeController(IWebHostEnvironment environment) : ControllerBase
    {
        [HttpGet]
        public IActionResult Get()
        {
            return environment.IsDevelopment() ? Redirect("/swagger") : NotFound();
        }
    }
}
