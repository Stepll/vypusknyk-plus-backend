using VypusknykPlus.Application.Services;

namespace VypusknykPlus.Application.DTOs.Admin;

public record ProductAttributeSetResponse(long CategoryId, List<AttributeTemplate> Attributes);
