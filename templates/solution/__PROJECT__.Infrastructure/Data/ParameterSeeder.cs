using Microsoft.EntityFrameworkCore;

using __PROJECT__.Domain.Entities;
using __PROJECT__.Domain.Enums;

namespace __PROJECT__.Infrastructure.Data;

public static class ParameterSeeder
{
    private static readonly (string TableName, string Description, string Icon)[] Cards =
    {
        ("rf_default_value", "Parameter Default", "SettingsApplications"),
        ("rf_email_provider", "Email Provider", "Email"),
        ("rf_email_template", "Email Template", "Email"),
        ("rf_files_upload_type", "Tipe Jenis File yang diupload", "FileCopy"),
        ("rf_group_access_report_set", "Akses Group untuk Report", "GroupWork"),
        ("rf_message", "Pesan", "Comment"),
        ("rf_notification_type", "Notification Type", "Notifications"),
        ("tb_parameter_system", "Parameter System", "SystemUpdateAlt"),
        ("tb_parameter_system_detail", "Parameter System Detail", "SettingsSystemDaydream"),
        ("tb_report_set", "Report Set", "Report"),
        ("tb_screen_menu", "Screen Menu", "Settings"),
    };

    public static async Task SeedAsync(__PROJECT__DbContext context, CancellationToken cancellationToken = default)
    {
        await SeedCardsAsync(context, cancellationToken);
        await SeedFieldsAsync(context, cancellationToken);
        await SeedEmailTemplatesAsync(context, cancellationToken);
        await SeedReferenceDataAsync(context, cancellationToken);
        await SeedScreensAsync(context, cancellationToken);
        await SeedReportAsync(context, cancellationToken);
        await SeedAccessAsync(context, cancellationToken);
    }

    private static async Task SeedCardsAsync(__PROJECT__DbContext context, CancellationToken cancellationToken)
    {
        foreach (var card in Cards)
        {
            var existing = await context.tb_parameter_system
                .FirstOrDefaultAsync(e => e.table_name == card.TableName, cancellationToken);
            var makerUrl = card.TableName == "tb_screen_menu"
                ? "/dashboard/maintenance/screen-menu-editor"
                : $"/dashboard/maintenance/parameter-system/maker/{card.TableName}";
            var approvalUrl = $"/dashboard/maintenance/parameter-system/approval/{card.TableName}";

            if (existing == null)
            {
                await context.tb_parameter_system.AddAsync(new tb_parameter_system
                {
                    table_name = card.TableName,
                    description = card.Description,
                    param_maker_url = makerUrl,
                    param_approval_url = approvalUrl,
                    is_param_maker = true,
                    is_param_approval = true,
                    is_param_upload = false,
                    icon = card.Icon,
                }, cancellationToken);
                continue;
            }

            existing.description = card.Description;
            existing.param_maker_url = makerUrl;
            existing.param_approval_url = approvalUrl;
            existing.is_param_maker = true;
            existing.is_param_approval = true;
            existing.is_param_upload = false;
            existing.icon = card.Icon;
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    private static async Task SeedFieldsAsync(__PROJECT__DbContext context, CancellationToken cancellationToken)
    {
        await AddFieldsAsync(context, "rf_default_value", cancellationToken, new[]
        {
            Field("def_code", "Code", "text", key: true, mandatory: true, order: 1),
            Field("def_name", "Name", "text", order: 2),
            Field("def_value", "Value", "text", order: 3),
            Field("is_active", "Active", "bit", order: 4),
        });

        await AddFieldsAsync(context, "rf_email_template", cancellationToken, new[]
        {
            Field("template_key", "Template Key", "text", key: true, mandatory: true, order: 1),
            Field("subject", "Subject", "text", mandatory: true, order: 2),
            Field("body_html", "Body HTML", "html", order: 3),
            Field("body_text", "Body Text", "textarea", order: 4),
            Field("is_active", "Active", "bit", order: 5),
        });

        await AddFieldsAsync(context, "rf_email_provider", cancellationToken, new[]
        {
            Field("id", "ID", "number", key: true, order: 1),
            Field("provider_type", "Type", "list", mandatory: true, order: 2,
                reff: "select N'SMTP' as value, N'SMTP' as text union all select N'GMAIL' as value, N'GMAIL' as text"),
            Field("provider_name", "Name", "text", order: 3),
            Field("from_email", "From Email", "text", mandatory: true, order: 4),
            Field("from_name", "From Name", "text", order: 5),
            Field("priority", "Priority", "number", order: 6),
            Field("smtp_host", "SMTP Host", "text", order: 7),
            Field("smtp_port", "SMTP Port", "number", order: 8),
            Field("smtp_username", "SMTP Username", "text", order: 9),
            Field("smtp_password", "SMTP Password", "password", order: 10),
            Field("gmail_client_id", "Gmail Client ID", "text", order: 11),
            Field("gmail_client_secret", "Gmail Client Secret", "password", order: 12),
            Field("gmail_refresh_token", "Gmail Refresh Token", "password", order: 13),
            Field("smtp_ssl", "SMTP SSL", "bit", order: 14),
            Field("is_active", "Active", "bit", order: 15),
        });

        await AddFieldsAsync(context, "rf_files_upload_type", cancellationToken, new[]
        {
            Field("files_upload_type_code", "Code", "text", key: true, mandatory: true, order: 1),
            Field("files_upload_type_T24_code", "T24 Code", "text", order: 2),
            Field("files_upload_type_name", "Name", "text", order: 3),
            Field("is_active", "Active", "bit", order: 4),
        });

        await AddFieldsAsync(context, "rf_group_access_report_set", cancellationToken, new[]
        {
            Field("id", "ID", "text", key: true, mandatory: true, order: 1),
            Field("group_id", "Group", "list", order: 2, reff: "select group_id as value, group_name as text from um_group_app where is_active=1 and is_deleted=0"),
            Field("report_set_id", "Report Set", "list", order: 3, reff: "select id as value, name as text from tb_report_set where is_active=1"),
            Field("is_active", "Active", "bit", order: 4),
        });

        await AddFieldsAsync(context, "rf_message", cancellationToken, new[]
        {
            Field("message_code", "Code", "text", key: true, mandatory: true, order: 1),
            Field("message_name", "Message", "text", order: 2),
            Field("is_active", "Active", "bit", order: 3),
            Field("is_default", "Default", "bit", order: 4),
        });

        await AddFieldsAsync(context, "rf_notification_type", cancellationToken, new[]
        {
            Field("id", "ID", "text", key: true, mandatory: true, order: 1),
            Field("short_text", "Short Text", "text", mandatory: true, order: 2),
            Field("long_text", "Long Text", "textarea", order: 3),
            Field("href", "Href", "text", order: 4),
            Field("is_send_mail", "Send Mail", "bit", order: 5),
            Field("is_send_web", "Send Web", "bit", order: 6),
            Field("is_active", "Active", "bit", order: 7),
        });

        await AddFieldsAsync(context, "tb_parameter_system", cancellationToken, new[]
        {
            Field("table_name", "Table Name", "text", key: true, mandatory: true, order: 1),
            Field("description", "Description", "text", order: 2),
            Field("param_maker_url", "Maker URL", "text", order: 3),
            Field("param_approval_url", "Approval URL", "text", order: 4),
            Field("is_param_maker", "Maker", "bit", order: 5),
            Field("is_param_approval", "Approval", "bit", order: 6),
            Field("is_param_upload", "Upload", "bit", order: 7),
            Field("icon", "Icon", "text", order: 8),
        });

        await AddFieldsAsync(context, "tb_parameter_system_detail", cancellationToken, new[]
        {
            Field("table_name", "Table Name", "text", key: true, mandatory: true, order: 1),
            Field("field_name", "Field Name", "text", key: true, mandatory: true, order: 2),
            Field("order_seq", "Order", "number", key: true, mandatory: true, order: 3),
            Field("field_desc", "Description", "text", order: 4),
            Field("field_key", "Key", "bit", order: 5),
            Field("field_type", "Type", "text", order: 6),
            Field("field_reff", "Reference", "text", order: 7),
            Field("is_mandatory", "Mandatory", "bit", order: 8),
            Field("is_group_by", "Group By", "bit", order: 9),
            Field("is_orderable", "Orderable", "bit", order: 10),
            Field("add_class", "CSS Class", "text", order: 11),
        });

        await AddFieldsAsync(context, "tb_report_set", cancellationToken, new[]
        {
            Field("id", "ID", "text", key: true, mandatory: true, order: 1),
            Field("name", "Name", "text", order: 2),
            Field("query_list", "Query List", "text", order: 3),
            Field("filter_param", "Filter Param", "text", order: 4),
            Field("detail_url", "Detail URL", "text", order: 5),
            Field("detail_param", "Detail Param", "text", order: 6),
            Field("query_list_param", "Query List Param", "text", order: 7),
            Field("status_approval", "Status Approval", "number", order: 8),
            Field("is_active", "Active", "bit", order: 9),
        });
    }

    private static async Task AddFieldsAsync(
        __PROJECT__DbContext context,
        string tableName,
        CancellationToken cancellationToken,
        IEnumerable<tb_parameter_system_detail> fields)
    {
        var existingByFieldName = (await context.tb_parameter_system_detail
                .Where(e => e.table_name == tableName)
                .ToListAsync(cancellationToken))
            .GroupBy(e => e.field_name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(e => e.Key, e => e.First(), StringComparer.OrdinalIgnoreCase);

        foreach (var field in fields)
        {
            field.table_name = tableName;
            if (!existingByFieldName.TryGetValue(field.field_name, out var existing))
            {
                await context.tb_parameter_system_detail.AddAsync(field, cancellationToken);
                existingByFieldName[field.field_name] = field;
                continue;
            }

            existing.field_desc = field.field_desc;
            existing.field_key = field.field_key;
            existing.field_type = field.field_type;
            existing.field_reff = field.field_reff;
            existing.is_mandatory = field.is_mandatory;
            existing.is_group_by = field.is_group_by;
            existing.is_orderable = field.is_orderable;
            existing.add_class = field.add_class;
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    private static tb_parameter_system_detail Field(
        string name,
        string description,
        string type,
        bool key = false,
        bool mandatory = false,
        int order = 0,
        string? reff = null) => new()
    {
        field_name = name,
        field_desc = description,
        field_type = type,
        field_key = key,
        is_mandatory = mandatory,
        order_seq = order,
        field_reff = reff,
        is_orderable = true,
    };

    private static async Task SeedReferenceDataAsync(__PROJECT__DbContext context, CancellationToken cancellationToken)
    {
        var now = DateTime.Now;
        var defaults = new (string Code, string Name, string Value)[]
        {
            ("TRESETMIN", "Password reset token expiry minutes", "60"),
            ("TACTVDAY", "Activation token expiry days", "7"),
            ("TRETRYMAX", "Email retry max attempts", "3"),
            ("TSHOWMIN", "Admin one-time link expiry minutes", "30"),
            ("PWDEXDAY", "Password expiry days", "30"),
            ("PWDWARNDAY", "Password warning days before expiry", "7"),
            ("PWDHISTCNT", "Password history count", "5"),
            ("LOCKOUTMIN", "Account lockout duration minutes", "15"),
            ("LOGIN2FA", "Login 2FA enabled", "false"),
            ("ADM2FA", "Force 2FA for admin role", "false"),
            ("V001", "Default age for rate in input", "35"),
            ("V005", "Default Plafon Max Capital", "0"),
            ("V006", "Default percent allocate gaji", "0"),
            ("V007", "Default percent provisi", "0"),
            ("V008", "Default percent premi asuransi", "0"),
            ("V018", "Default usia minimal berdasarkan rate asuransi", "18"),
            ("V021", "Default usia maksimal berdasarkan rate asuransi", "65"),
            ("V022", "Default waktu valid pengecekan SLIK dalam hari", "30"),
            ("NOTIF_MAIL", "Notification email enabled", "false"),
        };

        foreach (var item in defaults)
        {
            var existing = await context.rf_default_value
                .FirstOrDefaultAsync(e => e.def_code == item.Code, cancellationToken);
            if (existing != null)
            {
                if (!string.Equals(existing.def_name, item.Name, StringComparison.Ordinal))
                {
                    existing.def_name = item.Name;
                }

                continue;
            }

            var defaultValue = item.Value;
            var legacyCode = item.Code switch
            {
                "PWDEXDAY" => "V030",
                "PWDWARNDAY" => "V031",
                _ => null,
            };
            if (legacyCode != null)
            {
                var legacyValue = await context.rf_default_value
                    .Where(e => e.def_code == legacyCode)
                    .Select(e => e.def_value)
                    .FirstOrDefaultAsync(cancellationToken);
                if (!string.IsNullOrWhiteSpace(legacyValue))
                {
                    defaultValue = legacyValue;
                }
            }

            await context.rf_default_value.AddAsync(new rf_default_value
            {
                def_code = item.Code,
                def_name = item.Name,
                def_value = defaultValue,
                statusApproval = Const.StatusApproval.APPROVED,
                isActive = true,
                isDeleted = false,
                createdBy = "system",
                createdDate = now,
            }, cancellationToken);
        }

        var messages = new (string Code, string Name)[]
        {
            ("00", "Data berhasil di proses."),
            ("02", "Akun Anda telah di blokir."),
            ("03", "Salah password / sisa percobaan."),
            ("04", "First login, silakan ubah password."),
            ("11", "User Id sudah digunakan."),
            ("15", "Menu Unique sudah digunakan."),
            ("16", "Sesi Anda sudah habis."),
            ("19", "Data berhasil ditambahkan."),
            ("22", "Data berhasil diubah dan menunggu persetujuan."),
            ("25", "Data telah disetujui."),
        };
        var existingMessageCodes = await context.rf_message
            .Select(e => e.message_code)
            .ToHashSetAsync(cancellationToken);

        foreach (var item in messages)
        {
            if (existingMessageCodes.Contains(item.Code))
            {
                continue;
            }

            await context.rf_message.AddAsync(new rf_message
            {
                message_code = item.Code,
                message_name = item.Name,
                statusApproval = Const.StatusApproval.APPROVED,
                isActive = true,
                isDeleted = false,
                isDefault = item.Code == "00",
                createdBy = "system",
                createdDate = now,
            }, cancellationToken);
            existingMessageCodes.Add(item.Code);
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    private static bool IsSystemManaged(string? modifiedBy)
        => string.IsNullOrWhiteSpace(modifiedBy)
           || string.Equals(modifiedBy, "system", StringComparison.OrdinalIgnoreCase);

    private static async Task EnsureChildAsync(
        __PROJECT__DbContext context,
        string id,
        Action<tb_screen_menu_child> apply,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var existing = await context.tb_screen_menu_child
            .FirstOrDefaultAsync(e => e.screen_menu_child_id == id, cancellationToken);
        if (existing == null)
        {
            existing = new tb_screen_menu_child
            {
                screen_menu_child_id = id,
                createdBy = "system",
                createdDate = now,
            };
            apply(existing);
            await context.tb_screen_menu_child.AddAsync(existing, cancellationToken);
            return;
        }

        if (!IsSystemManaged(existing.modifiedBy))
        {
            return;
        }

        apply(existing);
    }

    private static async Task EnsureScreenAsync(
        __PROJECT__DbContext context,
        string id,
        Action<tb_screen_menu> apply,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var existing = await context.tb_screen_menu
            .FirstOrDefaultAsync(e => e.id == id, cancellationToken);
        if (existing == null)
        {
            existing = new tb_screen_menu
            {
                id = id,
                createdBy = "system",
                createdDate = now,
            };
            apply(existing);
            await context.tb_screen_menu.AddAsync(existing, cancellationToken);
            return;
        }

        if (!IsSystemManaged(existing.modifiedBy))
        {
            return;
        }

        apply(existing);
    }

    private static async Task EnsureImportProcessAsync(
        __PROJECT__DbContext context,
        string id,
        Action<tb_screen_menu_import_excel_process> apply,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var existing = await context.tb_screen_menu_import_excel_process
            .FirstOrDefaultAsync(e => e.screen_menu_import_excel_process_id == id, cancellationToken);
        if (existing == null)
        {
            existing = new tb_screen_menu_import_excel_process
            {
                screen_menu_import_excel_process_id = id,
                createdBy = "system",
                createdDate = now,
            };
            apply(existing);
            await context.tb_screen_menu_import_excel_process.AddAsync(existing, cancellationToken);
            return;
        }

        if (!IsSystemManaged(existing.modifiedBy))
        {
            return;
        }

        apply(existing);
    }

    private static async Task SeedScreensAsync(__PROJECT__DbContext context, CancellationToken cancellationToken)
    {
        var now = DateTime.Now;

        await EnsureChildAsync(context, "SMC-DEFAULT-VALUE", child =>
        {
            child.description = "Default Value Modal";
            child.type = "modal";
            child.modal_field = "[DefCode|Code:v];[DefName|Name:v];[DefValue|Value:v];[IsActive|Active:cb]";
            child.modal_detail_field_query = "SELECT def_code AS DefCode, def_name AS DefName, def_value AS DefValue, is_active AS IsActive FROM rf_default_value WHERE def_code = '{0}'";
            child.modal_detail_field_query_param = "[DefCode]";
            child.modal_save_process_query = "MERGE rf_default_value AS target USING (SELECT '{0}' AS def_code) AS source ON target.def_code = source.def_code WHEN MATCHED THEN UPDATE SET def_name = '{1}', def_value = '{2}', is_active = {3} WHEN NOT MATCHED THEN INSERT (def_code, def_name, def_value, is_active) VALUES ('{0}', '{1}', '{2}', {3});";
            child.modal_save_process_query_param = "[DefCode];[DefName];[DefValue];[IsActive]";
            child.isActive = true;
            child.isDeleted = false;
        }, now, cancellationToken);

        await EnsureChildAsync(context, "SMC-URL-DEMO", child =>
        {
            child.description = "Default Value URL";
            child.type = "url";
            child.url_action = "https://example.com/?code={0}";
            child.url_action_param = "[def_code]";
            child.isActive = true;
            child.isDeleted = false;
        }, now, cancellationToken);

        await EnsureScreenAsync(context, "SM-URL-DEMO", screen =>
        {
            screen.description = "URL Demo";
            screen.has_button_load = true;
            screen.has_button_process = false;
            screen.has_button_generate_txt = false;
            screen.has_button_export_excel = false;
            screen.has_button_add = false;
            screen.has_button_delete = false;
            screen.has_action_row = true;
            screen.has_button_import_excel = false;
            screen.field_filter = "[DefCode|Code:v];[DefName|Name:v]";
            screen.query_load = "SELECT def_code, def_name FROM rf_default_value";
            screen.screen_menu_child_id = "SMC-URL-DEMO";
            screen.statusApproval = Const.StatusApproval.APPROVED;
            screen.isActive = true;
            screen.isDeleted = false;
        }, now, cancellationToken);

        await EnsureScreenAsync(context, "SM-LOG", screen =>
        {
            screen.description = "Log";
            screen.has_button_load = true;
            screen.has_button_export_excel = true;
            screen.has_button_process = false;
            screen.has_button_generate_txt = false;
            screen.has_button_add = false;
            screen.has_button_delete = false;
            screen.has_action_row = false;
            screen.has_button_import_excel = false;
            screen.field_filter = "[LogType|Log Type:l:SELECT DISTINCT log_type as value, log_type as text FROM [dbo].[tb_log]];[DateFrom|From Date:d];[DateTo|To Date:d]";
            screen.query_load = "SELECT log_type, log_msg, created_date, created_by FROM [dbo].[tb_log] WHERE log_type NOT LIKE '%Check User Login%' AND log_type NOT LIKE '%CheckSession%' AND log_type NOT LIKE '%Check Group Login%'";
            screen.statusApproval = Const.StatusApproval.APPROVED;
            screen.isActive = true;
            screen.isDeleted = false;
        }, now, cancellationToken);

        await EnsureImportProcessAsync(context, "IMP-DEFAULT-VALUE", import =>
        {
            import.description = "Import Default Value";
            import.table_name = "rf_default_value";
            import.field_input = "Code=def_code,Name=def_name,Value=def_value,Active=is_active";
            import.with_approval = false;
            import.isActive = true;
            import.isDeleted = false;
        }, now, cancellationToken);

        await EnsureScreenAsync(context, "SM-DEFAULT-VALUE", screen =>
        {
            screen.description = "Default Value";
            screen.has_button_load = true;
            screen.has_button_process = false;
            screen.has_button_generate_txt = true;
            screen.has_button_export_excel = true;
            screen.has_button_add = true;
            screen.has_button_delete = true;
            screen.has_action_row = true;
            screen.has_button_import_excel = true;
            screen.field_filter = "[DefCode|Code:v];[DefName|Name:v];[IsActive|Active:cb]";
            screen.query_load = "SELECT def_code, def_name, def_value, is_active FROM rf_default_value WHERE COALESCE({0}, '') = '' OR def_code LIKE '%' + COALESCE({0}, '') + '%' OR def_name LIKE '%' + COALESCE({0}, '') + '%'";
            screen.query_load_param = "[searchTerm]";
            screen.query_delete = "DELETE FROM rf_default_value WHERE def_code = '{0}'";
            screen.query_delete_param = "[def_code]";
            screen.screen_menu_child_id = "SMC-DEFAULT-VALUE";
            screen.screen_menu_import_excel_process_id = "IMP-DEFAULT-VALUE";
            screen.statusApproval = Const.StatusApproval.APPROVED;
            screen.isActive = true;
            screen.isDeleted = false;
        }, now, cancellationToken);

        await context.SaveChangesAsync(cancellationToken);
    }

    private static async Task SeedReportAsync(__PROJECT__DbContext context, CancellationToken cancellationToken)
    {
        var now = DateTime.Now;
        var report = await context.tb_report_set
            .FirstOrDefaultAsync(e => e.id == "LOG", cancellationToken);
        if (report == null)
        {
            report = new tb_report_set
            {
                id = "LOG",
                createdBy = "system",
                createdDate = now,
            };
            context.tb_report_set.Add(report);
        }
        else if (!IsSystemManaged(report.modifiedBy))
        {
            return;
        }

        report.name = "Log";
        report.query_list = "SELECT log_type, log_msg, created_date, created_by FROM [dbo].[tb_log] WHERE log_type NOT LIKE '%Check User Login%' AND log_type NOT LIKE '%CheckSession%' AND log_type NOT LIKE '%Check Group Login%'";
        report.statusApproval = Const.StatusApproval.APPROVED;
        report.isActive = true;
        report.isDeleted = false;
        await context.SaveChangesAsync(cancellationToken);
    }

    private static async Task SeedAccessAsync(__PROJECT__DbContext context, CancellationToken cancellationToken)
    {
        var now = DateTime.Now;
        var access = await context.rf_group_access_report_set
            .FirstOrDefaultAsync(e => e.id == "GA001", cancellationToken);
        if (access == null)
        {
            access = new rf_group_access_report_set
            {
                id = "GA001",
                createdBy = "system",
                createdDate = now,
            };
            context.rf_group_access_report_set.Add(access);
        }
        else if (!IsSystemManaged(access.modifiedBy))
        {
            return;
        }

        access.group_id = Const.DEFAULT_GROUP_ID_ADMINISTRATOR_CODE;
        access.report_set_id = "LOG";
        access.statusApproval = Const.StatusApproval.APPROVED;
        access.isActive = true;
        access.isDeleted = false;
        await context.SaveChangesAsync(cancellationToken);
    }

    private static async Task SeedEmailTemplatesAsync(
        __PROJECT__DbContext context,
        CancellationToken cancellationToken)
    {
        var now = DateTime.Now;
        var template = await context.rf_email_template
            .FirstOrDefaultAsync(e => e.template_key == "LOGIN_2FA", cancellationToken);
        if (template == null)
        {
            await context.rf_email_template.AddAsync(new rf_email_template
            {
                template_key = "LOGIN_2FA",
                subject = "Your verification code",
                body_html = "<p>Hello {{full_name}},</p><p>Your verification code is <strong>{{otp}}</strong>.</p><p>This code expires in {{expiry_minutes}} minutes. If you did not attempt to sign in, ignore this message.</p>",
                body_text = "Hello {{full_name}},\n\nYour verification code is {{otp}}. This code expires in {{expiry_minutes}} minutes. If you did not attempt to sign in, ignore this message.",
                isActive = true,
                isDeleted = false,
                createdBy = "system",
                createdDate = now,
            }, cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
            return;
        }

        if (!IsSystemManaged(template.modifiedBy))
        {
            return;
        }

        template.subject = "Your verification code";
        template.body_html = "<p>Hello {{full_name}},</p><p>Your verification code is <strong>{{otp}}</strong>.</p><p>This code expires in {{expiry_minutes}} minutes. If you did not attempt to sign in, ignore this message.</p>";
        template.body_text = "Hello {{full_name}},\n\nYour verification code is {{otp}}. This code expires in {{expiry_minutes}} minutes. If you did not attempt to sign in, ignore this message.";
        template.isActive = true;
        template.isDeleted = false;
        await context.SaveChangesAsync(cancellationToken);
    }
}