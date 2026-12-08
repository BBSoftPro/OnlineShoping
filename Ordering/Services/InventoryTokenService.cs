using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;

namespace BasisBank.Orders.Api.Services {
    public class InventoryTokenService {
        private readonly SymmetricSecurityKey _key;

        public InventoryTokenService(IConfiguration configuration) {
            // A dedicated key can be supplied in deployment; existing JWT settings keep local startup working.
            var signingKey = configuration["InventoryAuth:SigningKey"] ?? configuration["Jwt:Key"]!;
            _key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey));
        }

        public string CreateToken() {
            var now = DateTime.UtcNow;
            var token = new JwtSecurityToken(
                issuer: "OrderingService",
                audience: "ProductCatalogInventory",
                claims: new[] { new Claim("scope", "inventory.write") },
                notBefore: now,
                expires: now.AddMinutes(5),
                signingCredentials: new SigningCredentials(_key, SecurityAlgorithms.HmacSha256));
            return new JwtSecurityTokenHandler().WriteToken(token);
        }
    }
}
