using Microsoft.EntityFrameworkCore;

using __PROJECT__.Domain.Entities;
using __PROJECT__.Domain.Enums;

namespace __PROJECT__.Infrastructure.Data;

public static class MenuSeeder
{
    private const string DocumentationUnique = "DOC";
    private const string DocumentationPageUnique = "DOC-FLOW";
    private const string DocumentationPageRoute = "/dashboard/documentation/framework-flows";
    private const string DocumentationComponent = "__PROJECT__.Shared.Pages.Documentation.FrameworkFlows, __PROJECT__.Shared";

    private static readonly (string Code, string Name)[] Icons =
    {
        ("Settings", "Settings"),
        ("EmojiPeople", "Emoji People"),
        ("Groups", "Groups"),
        ("Hail", "Hail"),
        ("MenuBook", "Menu Book"),
        ("AdminPanelSettings", "Admin Panel Settings"),
        ("FormatListBulleted", "Format List Bulleted"),
        ("Checklist", "Checklist"),
        ("AddModerator", "Add Moderator"),
        ("GppGood", "GPP Good"),
        ("Flag", "Flag"),
        ("PinDrop", "Pin Drop"),
        ("Science", "Science"),
        ("Email", "Email"),
    };

    private static readonly (string Unique, string Name, string? Url, string Level, string Parent, string Icon, int Order, string? Component)[] Menus =
    {
        ("MNT", "Setting", null, "A", "", "Settings", 1, null),

        ("MNT-USER", "User Maintenance", null, "B", "MNT", "EmojiPeople", 1, null),
        ("MNT-GRP", "Group Maintenance", null, "B", "MNT", "Groups", 2, null),
        ("MNT-ROLE", "Role Maintenance", null, "B", "MNT", "Hail", 3, null),
        ("MNT-MENU", "Menu Maintenance", null, "B", "MNT", "MenuBook", 4, null),
        ("MNT-PARAM", "Parameter Maintenance", null, "B", "MNT", "AdminPanelSettings", 5, null),
        ("MNT-DEMO", "Demo Screens", null, "B", "MNT", "Science", 6, null),

        ("MNT-USER-LST", "List", "/dashboard/maintenance/user-list", "D", "MNT-USER", "FormatListBulleted", 1, "__PROJECT__.Shared.Pages.Maintenance.UserList, __PROJECT__.Shared"),
        ("MNT-USER-APR", "Approval", "/dashboard/maintenance/user-approval", "D", "MNT-USER", "Checklist", 2, "__PROJECT__.Shared.Pages.Maintenance.UserApproval, __PROJECT__.Shared"),
        ("MNT-USER-FLAG", "User Flag", "/dashboard/maintenance/user-flag", "D", "MNT-USER", "Flag", 3, "__PROJECT__.Shared.Pages.Maintenance.UserFlag, __PROJECT__.Shared"),

        ("MNT-GRP-LST", "List", "/dashboard/maintenance/group-list", "D", "MNT-GRP", "FormatListBulleted", 1, "__PROJECT__.Shared.Pages.Maintenance.GroupList, __PROJECT__.Shared"),
        ("MNT-GRP-APR", "Approval", "/dashboard/maintenance/group-approval", "D", "MNT-GRP", "Checklist", 2, "__PROJECT__.Shared.Pages.Maintenance.GroupApproval, __PROJECT__.Shared"),

        ("MNT-ROLE-LST", "List", "/dashboard/maintenance/role-list", "D", "MNT-ROLE", "FormatListBulleted", 1, "__PROJECT__.Shared.Pages.Maintenance.RoleList, __PROJECT__.Shared"),
        ("MNT-ROLE-APR", "Approval", "/dashboard/maintenance/role-approval", "D", "MNT-ROLE", "Checklist", 2, "__PROJECT__.Shared.Pages.Maintenance.RoleApproval, __PROJECT__.Shared"),

        ("MNT-MENU-LST", "List", "/dashboard/maintenance/menu-list", "D", "MNT-MENU", "FormatListBulleted", 1, "__PROJECT__.Shared.Pages.Maintenance.MenuList, __PROJECT__.Shared"),
        ("MNT-MENU-APR", "Approval", "/dashboard/maintenance/menu-approval", "D", "MNT-MENU", "Checklist", 2, "__PROJECT__.Shared.Pages.Maintenance.MenuApproval, __PROJECT__.Shared"),
        ("MNT-MENU-MAP", "Mapping Menu", "/dashboard/maintenance/menu-map", "D", "MNT-MENU", "PinDrop", 3, "__PROJECT__.Shared.Pages.Maintenance.MenuMap, __PROJECT__.Shared"),

        ("MNT-PARAM-MKR", "Maker", "/dashboard/maintenance/parameter-system/maker", "D", "MNT-PARAM", "AddModerator", 1, "__PROJECT__.Shared.Pages.Maintenance.Parameter.ParameterSystem, __PROJECT__.Shared"),
        ("MNT-PARAM-APR", "Approval", "/dashboard/maintenance/parameter-system/approval", "D", "MNT-PARAM", "GppGood", 2, "__PROJECT__.Shared.Pages.Maintenance.Parameter.ParameterSystem, __PROJECT__.Shared"),

        ("MNT-DEMO-VAL", "Default Value", "SM-DEFAULT-VALUE", "D", "MNT-DEMO", "FormatListBulleted", 1, "DynamicScreen"),
        ("MNT-DEMO-URL", "URL Demo", "SM-URL-DEMO", "D", "MNT-DEMO", "PinDrop", 2, "DynamicScreen"),
    };

    private static bool IsSystemManaged(string? modifiedBy)
        => string.IsNullOrWhiteSpace(modifiedBy)
           || string.Equals(modifiedBy, "system", StringComparison.OrdinalIgnoreCase);

    public static async Task SeedAsync(__PROJECT__DbContext context, CancellationToken cancellationToken = default)
    {
        await EnsureDocumentationMenuAsync(context, cancellationToken);
        await RemoveEmailMenusAsync(context, cancellationToken);

        foreach (var icon in Icons)
        {
            if (!await context.enum_menu_icon.AnyAsync(e => e.menu_icon_code == icon.Code, cancellationToken))
            {
                await context.enum_menu_icon.AddAsync(new enum_menu_icon
                {
                    menu_icon_code = icon.Code,
                    menu_icon_name = icon.Name,
                    menu_icon_name_alternate = null,
                }, cancellationToken);
            }
        }

        var now = DateTime.Now;
        foreach (var item in Menus)
        {
            var entity = await context.um_menu
                .FirstOrDefaultAsync(e => e.menu_unique == item.Unique, cancellationToken);
            var isNew = entity == null;
            entity ??= new um_menu
            {
                menu_unique = item.Unique,
                createdBy = "system",
                createdDate = now,
            };

            var wasDeleted = entity.isDeleted == true;
            var systemManaged = IsSystemManaged(entity.modifiedBy);
            if (isNew || systemManaged)
            {
                entity.menu_name = item.Name;
                entity.menu_url = item.Url;
                entity.parent_level_id = item.Level;
                entity.menu_unique_parent = item.Parent;
                entity.menu_icon = item.Icon;
                entity.order_seq = item.Order;
                entity.component_type = item.Component;
                entity.statusApproval = Const.StatusApproval.APPROVED;
                entity.isActive = true;
                entity.isDeleted = false;
                entity.isLocked = false;
                entity.isDefault = false;
                entity.deletedBy = null;
                entity.deletedDate = null;
            }
            else if (wasDeleted)
            {
                entity.isActive = true;
                entity.isDeleted = false;
                entity.deletedBy = null;
                entity.deletedDate = null;
                entity.statusApproval = Const.StatusApproval.APPROVED;
            }

            if (isNew)
            {
                await context.um_menu.AddAsync(entity, cancellationToken);
            }
        }

        await context.SaveChangesAsync(cancellationToken);

        var seedUniques = Menus.Select(e => e.Unique).ToArray();
        var seededMenus = await context.um_menu
            .Where(e => seedUniques.Contains(e.menu_unique))
            .ToListAsync(cancellationToken);
        var seededMenuIds = seededMenus.Select(e => e.id).ToList();
        var mappings = await context.um_group_menu
            .Where(e => e.group_id == Const.DEFAULT_GROUP_ID_ADMINISTRATOR_CODE
                        && e.menu_id.HasValue
                        && seededMenuIds.Contains(e.menu_id.Value))
            .ToListAsync(cancellationToken);

        foreach (var menu in seededMenus)
        {
            var mapping = mappings.FirstOrDefault(e => e.menu_id == menu.id);
            if (mapping == null)
            {
                await context.um_group_menu.AddAsync(new um_group_menu
                {
                    group_id = Const.DEFAULT_GROUP_ID_ADMINISTRATOR_CODE,
                    menu_id = menu.id,
                    statusApproval = Const.StatusApproval.APPROVED,
                    isActive = true,
                    isDeleted = false,
                    isLocked = false,
                    isDefault = false,
                    createdBy = "system",
                    createdDate = now,
                }, cancellationToken);
                continue;
            }

            if (mapping.isDeleted == true || mapping.isActive == false)
            {
                mapping.isDeleted = false;
                mapping.isActive = true;
                mapping.deletedBy = null;
                mapping.deletedDate = null;
                mapping.statusApproval = Const.StatusApproval.APPROVED;
            }
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    private static async Task EnsureDocumentationMenuAsync(
        __PROJECT__DbContext context,
        CancellationToken cancellationToken)
    {
        var now = DateTime.Now;
        var root = await context.um_menu
            .FirstOrDefaultAsync(e => e.menu_unique == DocumentationUnique, cancellationToken);

        if (root == null)
        {
            root = new um_menu
            {
                menu_unique = DocumentationUnique,
                menu_name = "Docs",
                parent_level_id = "A",
                menu_unique_parent = string.Empty,
                menu_icon = "MenuBook",
                order_seq = 2,
                statusApproval = Const.StatusApproval.APPROVED,
                isActive = true,
                isDeleted = false,
                isLocked = false,
                isDefault = false,
                createdBy = "system",
                createdDate = now,
            };
            await context.um_menu.AddAsync(root, cancellationToken);
        }
        else if (IsSystemManaged(root.modifiedBy) || root.isDeleted == true)
        {
            root.menu_name = "Docs";
            root.parent_level_id = "A";
            root.menu_unique_parent = string.Empty;
            root.menu_icon = "MenuBook";
            root.order_seq = 2;
            root.statusApproval = Const.StatusApproval.APPROVED;
            root.isActive = true;
            root.isDeleted = false;
            root.deletedBy = null;
            root.deletedDate = null;
        }

        var page = await context.um_menu
            .FirstOrDefaultAsync(e => e.menu_unique == DocumentationPageUnique, cancellationToken);

        if (page == null)
        {
            page = new um_menu
            {
                menu_unique = DocumentationPageUnique,
                menu_name = "Framework Flows",
                menu_url = DocumentationPageRoute,
                parent_level_id = "D",
                menu_unique_parent = DocumentationUnique,
                menu_icon = "Description",
                order_seq = 1,
                component_type = DocumentationComponent,
                statusApproval = Const.StatusApproval.APPROVED,
                isActive = true,
                isDeleted = false,
                isLocked = false,
                isDefault = false,
                createdBy = "system",
                createdDate = now,
            };
            await context.um_menu.AddAsync(page, cancellationToken);
        }
        else if (IsSystemManaged(page.modifiedBy) || page.isDeleted == true)
        {
            page.menu_name = "Framework Flows";
            page.menu_url = DocumentationPageRoute;
            page.parent_level_id = "D";
            page.menu_unique_parent = DocumentationUnique;
            page.menu_icon = "Description";
            page.order_seq = 1;
            page.component_type = DocumentationComponent;
            page.statusApproval = Const.StatusApproval.APPROVED;
            page.isActive = true;
            page.isDeleted = false;
            page.deletedBy = null;
            page.deletedDate = null;
        }

        await context.SaveChangesAsync(cancellationToken);

        var groupIds = await context.um_group_app
            .Where(e => e.isActive != false && e.isDeleted != true)
            .Select(e => e.group_id)
            .ToListAsync(cancellationToken);
        var menuIds = new[] { root.id, page.id };
        var existingMappings = await context.um_group_menu
            .Where(e => e.menu_id.HasValue && menuIds.Contains(e.menu_id.Value))
            .ToListAsync(cancellationToken);

        foreach (var groupId in groupIds)
        {
            foreach (var menuId in menuIds)
            {
                var mapping = existingMappings.FirstOrDefault(e =>
                    string.Equals(e.group_id, groupId, StringComparison.Ordinal)
                    && e.menu_id == menuId);
                if (mapping == null)
                {
                    await context.um_group_menu.AddAsync(new um_group_menu
                    {
                        group_id = groupId,
                        menu_id = menuId,
                        statusApproval = Const.StatusApproval.APPROVED,
                        isActive = true,
                        isDeleted = false,
                        isLocked = false,
                        isDefault = false,
                        createdBy = "system",
                        createdDate = now,
                    }, cancellationToken);
                    continue;
                }

                if (mapping.isDeleted == true || mapping.isActive == false)
                {
                    mapping.isDeleted = false;
                    mapping.isActive = true;
                    mapping.deletedBy = null;
                    mapping.deletedDate = null;
                    mapping.statusApproval = Const.StatusApproval.APPROVED;
                }
            }
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    private static async Task RemoveEmailMenusAsync(
        __PROJECT__DbContext context,
        CancellationToken cancellationToken)
    {
        var root = await context.um_menu
            .FirstOrDefaultAsync(e => e.menu_unique == "MNT-EMAIL", cancellationToken);
        if (root == null)
        {
            return;
        }

        var menuIds = new List<long> { root.id };
        var parentCodes = new List<string> { "MNT-EMAIL" };

        while (parentCodes.Count > 0)
        {
            var children = await context.um_menu
                .Where(e => e.menu_unique_parent != null && parentCodes.Contains(e.menu_unique_parent))
                .ToListAsync(cancellationToken);
            if (children.Count == 0)
            {
                break;
            }

            menuIds.AddRange(children.Select(e => e.id));
            parentCodes = children
                .Where(e => !string.IsNullOrWhiteSpace(e.menu_unique))
                .Select(e => e.menu_unique!)
                .ToList();
        }

        var mappings = await context.um_group_menu
            .Where(e => e.menu_id.HasValue && menuIds.Contains(e.menu_id.Value))
            .ToListAsync(cancellationToken);
        context.um_group_menu.RemoveRange(mappings);

        var menus = await context.um_menu
            .Where(e => menuIds.Contains(e.id))
            .ToListAsync(cancellationToken);
        context.um_menu.RemoveRange(menus);

        await context.SaveChangesAsync(cancellationToken);
    }
}